using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ExcelDataReader.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Newtonsoft.Json;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Inventory;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public class InventoryImportService : IInventoryImportService
    {
        private const int MaxListOptions = 50;
        private const int MaxTagsListed = 60;

        /// <summary>Snipe-IT's own report columns. Any other column is a custom field.</summary>
        private static readonly HashSet<string> ReportColumns = new HashSet<string>
        {
            "id", "company", "assetname", "name", "image", "assettag", "model", "modelno", "modelnumber", "category", "manufacturer", "serial",
            "purchased", "purchasedate", "cost", "purchasecost", "eol", "eoldate", "asseteoldate", "warranty", "warrantymonths", "warrantyexpires",
            "currentvalue", "diff", "fullydepreciated", "age", "ordernumber", "supplier", "location", "defaultlocation", "address", "city", "state",
            "country", "zip", "checkedout", "checkedoutto", "type", "checkedoutassettag", "username", "usercompany", "email", "employeeno",
            "employeenumber", "manager", "department", "title", "jobtitle", "phone", "useraddress", "usercity", "userstate", "usercountry", "userzip",
            "status", "checkoutdate", "lastcheckout", "lastcheckindate", "lastcheckin", "expectedcheckindate", "expectedcheckin", "createdby",
            "createdat", "updatedat", "deleted", "lastaudit", "nextauditdate", "nextaudit", "checkouts", "checkins", "requests", "requestable",
            "byod", "notes", "url"
        };

        private static readonly Regex Integer = new Regex(@"\d+", RegexOptions.Compiled);

        // Snipe-IT writes an asset that holds another one as "#TAG - Model" or, before 8.3.5, "(TAG) - Model".
        private static readonly Regex ListedAsset = new Regex(@"(?:^|\s)[#(](.+?)\)? - ", RegexOptions.Compiled);
        private static readonly string[] YesValues = { "yes", "true", "1", "taip" };

        private readonly IUnitOfWork2 _uow;
        private readonly ISystemClock _clock;
        private readonly DbSet<InventoryAsset> _assets;
        private readonly DbSet<ApplicationUser> _users;

        public InventoryImportService(IUnitOfWork2 uow, ISystemClock clock)
        {
            _uow = uow;
            _clock = clock;
            _assets = uow.GetDbSet<InventoryAsset>();
            _users = uow.GetDbSet<ApplicationUser>();
        }

        public async Task<InventoryImportResultDto> ImportAsync(InventoryImportSource file, bool updateExisting, bool isPreview, UserAndOrganizationDto userOrg)
        {
            InventoryTable table;
            try
            {
                table = InventoryTable.Read(file.Content, file.FileName);
            }
            catch (Exception e) when (e is ExcelReaderException or InvalidDataException)
            {
                return new InventoryImportResultDto { Error = "unreadableFile" };
            }

            if (!table.Has("assettag"))
            {
                return new InventoryImportResultDto { Error = "unknownFile" };
            }

            var job = new Job(table, updateExisting, userOrg);
            await using var transaction = await _assets.GetService<ICurrentDbContext>().Context.Database.BeginTransactionAsync();
            await ImportAssetsAsync(job, await InventoryCatalog.LoadAsync(_uow, userOrg.OrganizationId));
            await InventoryRules.SaveAsync(_uow, userOrg.UserId, "The file repeats a name, tag or serial that already exists");
            if (isPreview)
            {
                await transaction.RollbackAsync();
            }
            else
            {
                await KeepDatesAsync(job);
                await transaction.CommitAsync();
            }

            job.Result.IsSaved = !isPreview;
            job.Result.IgnoredColumns = table.UnreadHeaders.ToList();
            job.Result.Issues = job.Result.Issues.OrderBy(issue => issue.Row.HasValue).ToList();
            return job.Result;
        }

        /// <summary>Saving a new row stamps it with the current time, so the dates from the report go in afterwards.</summary>
        private async Task KeepDatesAsync(Job job)
        {
            foreach (var (asset, input) in job.Dated)
            {
                asset.Created = input.Created.Value;
                if (input.Updated >= input.Created && input.Updated <= asset.Modified)
                {
                    asset.Modified = input.Updated.Value;
                }
            }

            await _uow.SaveChangesAsync(useMetaTracking: false);
        }

        /// <summary>The report has no field types, so a new field gets the one its values look like.</summary>
        private static List<InventoryField> CustomFields(Job job, InventoryCatalog catalog)
        {
            var fields = new List<InventoryField>();
            var added = new List<string>();
            foreach (var header in job.Table.Headers.Where(header => header.Length <= InventoryField.MaxNameLength))
            {
                var key = InventoryTable.Key(header);
                if (key.Length == 0 || ReportColumns.Contains(key))
                {
                    continue;
                }

                var values = job.Table.Rows.Select(row => job.Table.Get(row, key)).Where(value => value != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var field = catalog.Fields.Values.FirstOrDefault(known => InventoryTable.Key(known.Name) == key);
                if (field == null && values.Count > 0)
                {
                    field = catalog.AddField(header);
                    field.Element = ElementFor(values);
                    added.Add(header);
                }

                if (field != null && !fields.Contains(field))
                {
                    fields.Add(field);
                }
            }

            if (added.Count > 0)
            {
                job.Also("fields", added.Count);
                job.Warn(null, "fieldsCreated", string.Join(", ", added));
            }

            return fields;
        }

        private static InventoryFieldElement ElementFor(IReadOnlyCollection<string> values)
        {
            // "Charger, Cable" next to "Charger" is a choice of several, while "1,5" next to "2,5" is not.
            var parts = values.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (values.Any(value => value.Contains(',')) && parts.Distinct(StringComparer.OrdinalIgnoreCase).Count() < values.Count)
            {
                return InventoryFieldElement.Checkbox;
            }

            return values.Count <= MaxListOptions ? InventoryFieldElement.List : InventoryFieldElement.Text;
        }

        /// <summary>
        /// The report doesn't name fieldsets, so models share one per category with the fields that category uses.
        /// A fieldset that was picked by hand stays as it is.
        /// </summary>
        private static void GiveFieldset(Job job, InventoryCatalog catalog, InventoryModel model, IReadOnlyDictionary<string, List<InventoryField>> fieldsByCategory)
        {
            var name = model.Category?.Name;
            if (name == null
                || name.Length > InventoryFieldset.MaxNameLength
                || !fieldsByCategory.TryGetValue(name, out var fields)
                || fields.Count == 0
                || (model.Fieldset != null && !InventoryRules.SameName(model.Fieldset.Name, name)))
            {
                return;
            }

            if (model.Fieldset == null)
            {
                if (!catalog.Fieldsets.TryGetValue(name, out var fieldset))
                {
                    fieldset = catalog.AddFieldset(name);
                    job.Also("fieldsets");
                }

                model.Fieldset = fieldset;
            }

            foreach (var field in fields.Where(field => !Contains(model.Fieldset, field)))
            {
                model.Fieldset.Fields.Add(new InventoryFieldsetField { Field = field, Position = model.Fieldset.Fields.Count });
            }
        }

        private static void FillModel(Job job, InventoryCatalog catalog, InventoryTableRow row, InventoryModel model)
        {
            var category = job.Entry(catalog, row, InventoryListKind.Category, "category");
            if (category != null && model.Category == null)
            {
                model.Category = category;
            }

            var manufacturer = job.Entry(catalog, row, InventoryListKind.Manufacturer, "manufacturer");
            if (manufacturer != null && model.ManufacturerId == null && model.Manufacturer == null)
            {
                model.Manufacturer = manufacturer;
            }

            var number = job.Table.Get(row, "modelnumber", "modelno");
            if (number != null && number.Length <= InventoryModel.MaxModelNumberLength && model.ModelNumber == null)
            {
                model.ModelNumber = number;
            }
        }

        private static bool Contains(InventoryFieldset fieldset, InventoryField field)
        {
            return fieldset.Fields.Any(row => row.Field == field || (field.Id != 0 && row.FieldId == field.Id));
        }

        private static string Day(DateOnly? date)
        {
            return date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private async Task ImportAssetsAsync(Job job, InventoryCatalog catalog)
        {
            var organizationId = job.UserOrg.OrganizationId;
            var existing = await _assets
                .Include(asset => asset.Values)
                .Include(asset => asset.Status)
                .Where(asset => asset.OrganizationId == organizationId)
                .ToListAsync();
            var byTag = existing.ToDictionary(asset => asset.AssetTag, StringComparer.OrdinalIgnoreCase);
            var serials = existing.Where(asset => asset.Serial != null).ToDictionary(asset => asset.Serial, StringComparer.OrdinalIgnoreCase);
            var people = await PeopleAsync(organizationId);
            var table = job.Table;
            var fields = CustomFields(job, catalog);
            var fieldsByCategory = table.Rows
                .Where(row => table.Get(row, "category") != null)
                .GroupBy(row => table.Get(row, "category"), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => fields.Where(field => group.Any(row => table.Get(row, InventoryTable.Key(field.Name)) != null)).ToList(),
                    StringComparer.OrdinalIgnoreCase);

            // Models are told apart by name here, while Snipe-IT can have the same name from several manufacturers.
            var sharedNames = table.Rows
                .Where(row => table.Get(row, "model") != null && table.Get(row, "manufacturer") != null)
                .GroupBy(row => table.Get(row, "model"), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Select(row => table.Get(row, "manufacturer")).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in sharedNames)
            {
                job.Warn(null, "modelSplit", name);
            }

            // People's assets are in an office. Anywhere else, a deployed asset without a holder belongs to the room.
            var offices = table.Rows
                .Where(row => table.Get(row, "email", "username") != null && table.Get(row, "location") != null)
                .Select(row => table.Get(row, "location"))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lastEvents = await _assets
                .Where(asset => asset.OrganizationId == organizationId && asset.Events.Any())
                .Select(asset => new { asset.Id, Last = asset.Events.Max(row => row.Created) })
                .ToDictionaryAsync(asset => asset.Id, asset => asset.Last);
            var holders = new Holders(byTag, people, offices, lastEvents);
            var notOnModel = new SortedDictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assignments = new List<(InventoryTableRow Row, AssetInput Input, InventoryAsset Asset, bool IsNew, List<InventoryChangeDto> Changes)>();

            foreach (var row in job.Table.Rows)
            {
                var input = ReadAsset(job, row, sharedNames);
                if (input == null)
                {
                    continue;
                }

                if (!seen.Add(input.Tag))
                {
                    job.Skip(row, "tagRepeated", input.Tag);
                    continue;
                }

                var asset = byTag.GetValueOrDefault(input.Tag);
                var isNew = asset == null;
                if (!isNew && !job.UpdateExisting)
                {
                    job.Count(false, false);
                    continue;
                }

                if (input.Serial != null && serials.TryGetValue(input.Serial, out var owner) && owner != asset)
                {
                    job.Warn(row, "serialTaken", $"{input.Serial} ({owner.AssetTag})");
                    input.Serial = null;
                }

                if (isNew && input.ModelName == null)
                {
                    job.Skip(row, "modelMissing", input.Tag);
                    continue;
                }

                if (isNew)
                {
                    asset = new InventoryAsset { OrganizationId = organizationId, AssetTag = input.Tag };
                    _assets.Add(asset);
                    byTag.Add(input.Tag, asset);
                }
                else if (asset.Serial != null && input.Serial != null)
                {
                    serials.Remove(asset.Serial);
                }

                if (input.Serial != null)
                {
                    serials[input.Serial] = asset;
                }

                var changes = new List<InventoryChangeDto>();
                Apply(job, catalog, row, asset, input, fieldsByCategory, changes);
                foreach (var field in fields)
                {
                    ApplyField(job, row, asset, field, notOnModel, changes);
                }

                assignments.Add((row, input, asset, isNew, changes));
            }

            // Second pass, because an asset can be checked out to one that comes later in the file.
            foreach (var (row, input, asset, isNew, changes) in assignments)
            {
                if (isNew)
                {
                    var created = Event(job, InventoryEventType.Created);
                    if (input.Created <= _clock.UtcNow)
                    {
                        created.Created = input.Created.Value;
                        created.ActorId = null;
                        job.Dated.Add((asset, input));
                    }

                    asset.Events.Add(created);
                }

                var isAssigned = Assign(job, catalog, row, input, asset, holders);
                if (!isNew && changes.Count > 0)
                {
                    var updated = Event(job, InventoryEventType.Updated);
                    updated.Changes = JsonConvert.SerializeObject(changes);
                    asset.Events.Add(updated);
                }

                job.Count(isNew, changes.Count > 0 || isAssigned);
            }

            if (!table.Has("createdat") && assignments.Any(assignment => assignment.IsNew))
            {
                job.Warn(null, "createdMissing", null);
            }

            if (holders.Unknown.Count > 0)
            {
                var more = holders.Unknown.Count > MaxTagsListed ? "…" : string.Empty;
                job.Warn(null, "holderUnknown", string.Join(", ", holders.Unknown.Take(MaxTagsListed)) + more, holders.Unknown.Count);
            }

            foreach (var (field, count) in notOnModel)
            {
                job.Warn(null, "fieldNotOnModel", $"{field} ({count})");
            }
        }

        private static DateTime? Moment(string text)
        {
            return InventoryTable.TryMoment(text ?? string.Empty, out var moment) ? InventoryRules.ToUtc(moment) : null;
        }

        private static AssetInput ReadAsset(Job job, InventoryTableRow row, HashSet<string> sharedNames)
        {
            var table = job.Table;
            var tag = table.Get(row, "assettag");
            var model = table.Get(row, "model");
            var manufacturer = table.Get(row, "manufacturer");
            var input = new AssetInput
            {
                Tag = tag,
                Serial = table.Get(row, "serial"),
                ModelName = model != null && manufacturer != null && sharedNames.Contains(model) ? $"{model} ({manufacturer})" : model,
                OrderNumber = table.Get(row, "ordernumber"),
                Notes = table.Get(row, "notes")
            };

            if (tag == null)
            {
                // A row with neither a tag nor a model is the totals row of an export.
                if (input.ModelName != null)
                {
                    job.Skip(row, "tagMissing", input.Serial ?? input.ModelName);
                }

                return null;
            }

            foreach (var (value, limit) in new[]
                     {
                         (tag, InventoryAsset.MaxTagLength),
                         (input.Serial, InventoryAsset.MaxSerialLength),
                         (input.ModelName, InventoryModel.MaxNameLength),
                         (input.OrderNumber, InventoryAsset.MaxOrderNumberLength),
                         (input.Notes, InventoryAsset.MaxNotesLength)
                     })
            {
                if (value?.Length > limit)
                {
                    job.Skip(row, "tooLong", value[..60] + "…");
                    return null;
                }
            }

            if (!job.TryDate(row, out var purchased, "purchased", "purchasedate")
                || !job.TryDate(row, out var eol, "eol", "eoldate", "asseteoldate")
                || !job.TryDate(row, out _, "checkoutdate", "lastcheckout")
                || !job.TryDate(row, out _, "createdat")
                || !job.TryDate(row, out _, "updatedat"))
            {
                return null;
            }

            input.PurchaseDate = purchased;
            input.EolDate = eol;
            input.CheckedOut = Moment(table.Get(row, "checkoutdate", "lastcheckout"));
            input.Created = Moment(table.Get(row, "createdat"));
            input.Updated = Moment(table.Get(row, "updatedat"));

            var cost = table.Get(row, "cost", "purchasecost");
            if (cost != null)
            {
                if (!InventoryTable.TryMoney(cost, out var amount) || amount < 0)
                {
                    job.Skip(row, "costInvalid", cost);
                    return null;
                }

                input.PurchaseCost = Math.Round(amount, 2);
            }

            var warranty = Integer.Match(table.Get(row, "warranty", "warrantymonths") ?? string.Empty);
            if (warranty.Success && int.TryParse(warranty.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var months) && months > 0)
            {
                if (months > InventoryAsset.MaxMonths)
                {
                    job.Skip(row, "warrantyInvalid", warranty.Value);
                    return null;
                }

                input.WarrantyMonths = months;
            }

            var requestable = table.Get(row, "requestable");
            input.IsRequestable = requestable == null ? null : YesValues.Contains(requestable.ToLowerInvariant());

            // Read later, or worked out from other columns, so that a file with nothing new doesn't list them as unused.
            table.Get(row, "warrantyexpires", "status", "supplier", "defaultlocation", "city", "modelno", "modelnumber", "checkedout", "type");
            return input;
        }

        private static void Apply(Job job, InventoryCatalog catalog, InventoryTableRow row, InventoryAsset asset, AssetInput input, IReadOnlyDictionary<string, List<InventoryField>> fieldsByCategory, List<InventoryChangeDto> changes)
        {
            if (input.ModelName != null)
            {
                var model = catalog.Models.GetValueOrDefault(input.ModelName);
                if (model == null)
                {
                    model = catalog.AddModel(input.ModelName);
                    job.Also("models");
                }

                FillModel(job, catalog, row, model);
                GiveFieldset(job, catalog, model, fieldsByCategory);
                var current = asset.Model ?? catalog.Models.Values.FirstOrDefault(known => known.Id != 0 && known.Id == asset.ModelId);
                Set("model", current, model, value => value?.Name, value => asset.Model = value);
                asset.Model = model;
                foreach (var stale in asset.Values.Where(value => model.Fieldset == null || !Contains(model.Fieldset, value.Field)).ToList())
                {
                    asset.Values.Remove(stale);
                }
            }
            else
            {
                asset.Model ??= catalog.Models.Values.First(known => known.Id == asset.ModelId);
            }

            var statusName = job.Table.Get(row, "status");
            if (statusName != null && statusName.Length <= InventoryStatus.MaxNameLength)
            {
                var (status, isNew) = catalog.Status(statusName);
                if (isNew)
                {
                    job.Also("statuses");
                    job.Warn(null, "statusCreated", status.Name);
                }

                if (asset.AssigneeType == null || status.Type == InventoryStatusType.Deployed)
                {
                    Set("status", asset.Status, status, value => value?.Name, value => asset.Status = value);
                }
                else if (!statusName.EndsWith("(deployed)", StringComparison.OrdinalIgnoreCase))
                {
                    job.Warn(row, "stillCheckedOut", $"{asset.AssetTag} ({statusName})");
                }
            }

            asset.Status ??= DefaultStatus(catalog, InventoryStatusType.Ready);

            Set("serial", asset.Serial, input.Serial ?? asset.Serial, value => value, value => asset.Serial = value);
            Set("orderNumber", asset.OrderNumber, input.OrderNumber ?? asset.OrderNumber, value => value, value => asset.OrderNumber = value);
            Set("notes", asset.Notes, input.Notes ?? asset.Notes, value => value, value => asset.Notes = value);
            Set("purchaseDate", asset.PurchaseDate, input.PurchaseDate ?? asset.PurchaseDate, Day, value => asset.PurchaseDate = value);
            Set("purchaseCost", asset.PurchaseCost, input.PurchaseCost ?? asset.PurchaseCost, value => value?.ToString("0.00", CultureInfo.InvariantCulture), value => asset.PurchaseCost = value);
            Set("eolDate", asset.EolDate, input.EolDate ?? asset.EolDate, Day, value => asset.EolDate = value);
            Set("warrantyMonths", asset.WarrantyMonths, input.WarrantyMonths ?? asset.WarrantyMonths, value => value?.ToString(CultureInfo.InvariantCulture), value => asset.WarrantyMonths = value);
            Set("requestable", asset.IsRequestable, input.IsRequestable ?? asset.IsRequestable, value => value ? "yes" : "no", value => asset.IsRequestable = value);
            asset.WarrantyExpires = InventoryRules.WarrantyExpires(asset.PurchaseDate, asset.WarrantyMonths);

            SetEntry("supplier", InventoryListKind.Supplier, asset.SupplierId, value => asset.Supplier = value, "supplier");
            SetEntry("location", InventoryListKind.Location, asset.LocationId, value => asset.Location = value, "location");
            var city = job.Table.Get(row, "city");
            if (city != null && asset.Location is { Details: null } && city.Length <= InventoryListEntry.MaxDetailsLength)
            {
                asset.Location.Details = city;
            }

            SetEntry("defaultLocation", InventoryListKind.Location, asset.DefaultLocationId, value => asset.DefaultLocation = value, "defaultlocation");

            void Set<T>(string field, T from, T to, Func<T, string> text, Action<T> assign)
            {
                if (!EqualityComparer<T>.Default.Equals(from, to))
                {
                    assign(to);
                    changes.Add(new InventoryChangeDto { Field = field, From = text(from), To = text(to) });
                }
            }

            void SetEntry(string field, InventoryListKind kind, int? currentId, Action<InventoryListEntry> assign, string column)
            {
                var entry = job.Entry(catalog, row, kind, column);
                if (entry != null && (entry.Id == 0 || entry.Id != currentId))
                {
                    assign(entry);
                    changes.Add(new InventoryChangeDto { Field = field, From = catalog.EntryName(currentId), To = entry.Name });
                }
            }
        }

        private static void ApplyField(Job job, InventoryTableRow row, InventoryAsset asset, InventoryField field, IDictionary<string, int> notOnModel, List<InventoryChangeDto> changes)
        {
            var text = job.Table.Get(row, InventoryTable.Key(field.Name));
            if (text == null)
            {
                return;
            }

            if (asset.Model.Fieldset == null || !Contains(asset.Model.Fieldset, field))
            {
                notOnModel[field.Name] = notOnModel.TryGetValue(field.Name, out var count) ? count + 1 : 1;
                return;
            }

            if (field.Element == InventoryFieldElement.Checkbox)
            {
                text = InventoryRules.JoinLines(text.Split(',', '|'));
            }

            if (text == null || text.Length > InventoryAssetValue.MaxValueLength)
            {
                return;
            }

            if (field.Element != InventoryFieldElement.Text)
            {
                var options = InventoryRules.SplitLines(field.Options);
                var added = InventoryRules.SplitLines(text).Except(options, StringComparer.OrdinalIgnoreCase).ToList();
                if (added.Count > 0)
                {
                    field.Options = InventoryRules.JoinLines(options.Concat(added));
                    if (field.Id != 0)
                    {
                        job.Also("options", added.Count);
                    }
                }
            }

            var value = asset.Values.FirstOrDefault(existing => existing.Field == field || (field.Id != 0 && existing.FieldId == field.Id));
            if (value?.Value == text)
            {
                return;
            }

            changes.Add(new InventoryChangeDto { Field = field.Name, IsCustom = true, From = value?.Value.Replace("\n", ", "), To = text.Replace("\n", ", ") });
            if (value == null)
            {
                asset.Values.Add(new InventoryAssetValue { Field = field, Value = text });
            }
            else
            {
                value.Value = text;
            }
        }

        private static InventoryStatus DefaultStatus(InventoryCatalog catalog, InventoryStatusType type)
        {
            return catalog.Statuses.Values.Where(status => status.Type == type).OrderBy(status => status.Id == 0).ThenBy(status => status.Id).First();
        }

        private bool Assign(
            Job job,
            InventoryCatalog catalog,
            InventoryTableRow row,
            AssetInput input,
            InventoryAsset asset,
            Holders holders)
        {
            var table = job.Table;
            var name = table.Get(row, "checkedout", "checkedoutto");
            var type = table.Has("checkedout") ? table.Get(row, "type")?.ToLowerInvariant() : null;
            var email = table.Get(row, "email");
            var userName = table.Get(row, "username");
            var who = email ?? userName ?? name;
            string userId = null;
            InventoryAsset target = null;
            InventoryListEntry location = null;
            if (who == null)
            {
                var status = table.Get(row, "status") ?? string.Empty;
                var isDeployed = asset.Status.Type == InventoryStatusType.Deployed || status.EndsWith("(deployed)", StringComparison.OrdinalIgnoreCase);
                if (!isDeployed || asset.AssigneeType != null)
                {
                    return false;
                }

                var room = table.Get(row, "location");
                var isAvailable = status.EndsWith("(deployable)", StringComparison.OrdinalIgnoreCase);
                location = room == null || isAvailable || holders.Offices.Contains(room) || table.Has("checkedout", "checkedoutto") ? null : catalog.FindEntry(InventoryListKind.Location, room);
                if (location == null)
                {
                    holders.Unknown.Add(asset.AssetTag);
                    return false;
                }

                job.WarnTogether("heldByRoom", null);
            }
            else
            {
                if (type is null or "user")
                {
                    userId = holders.People.Find(email, userName, name);
                }

                if (userId == null && name?.Length <= InventoryListEntry.MaxNameLength)
                {
                    location = type switch
                    {
                        "location" => job.Entry(catalog, InventoryListKind.Location, name),
                        null => catalog.FindEntry(InventoryListKind.Location, name),
                        _ => null
                    };
                }

                if (userId == null && location == null && name != null && type is null or "asset")
                {
                    target = holders.ByTag.GetValueOrDefault(table.Get(row, "checkedoutassettag") ?? name) ?? holders.ByTag.GetValueOrDefault(ListedAsset.Match(name).Groups[1].Value);
                }

                if (target == asset)
                {
                    target = null;
                }

                if (userId == null && location == null && target == null)
                {
                    job.WarnTogether(holders.People.IsAmbiguous(name) ? "assigneeAmbiguous" : "assigneeNotFound", who);
                    return false;
                }
            }

            if (asset.AssigneeType != null)
            {
                if ((userId != null && string.Equals(asset.AssignedUserId, userId, StringComparison.OrdinalIgnoreCase))
                    || (location != null && location.Id != 0 && asset.AssignedLocationId == location.Id)
                    || (target != null && target.Id != 0 && asset.AssignedAssetId == target.Id))
                {
                    return false;
                }

                var checkedIn = Handover(InventoryEventType.CheckedIn);
                checkedIn.AssigneeType = asset.AssigneeType;
                checkedIn.AssignedUserId = asset.AssignedUserId;
                checkedIn.AssignedAssetId = asset.AssignedAssetId;
                checkedIn.AssignedLocationId = asset.AssignedLocationId;
                asset.Events.Add(checkedIn);
            }

            if (asset.Status.Type != InventoryStatusType.Deployed)
            {
                job.Warn(row, "statusSetToDeployed", $"{asset.AssetTag} ({asset.Status.Name})");
                asset.Status = DefaultStatus(catalog, InventoryStatusType.Deployed);
            }

            asset.AssigneeType = userId != null ? InventoryAssigneeType.User : location != null ? InventoryAssigneeType.Location : InventoryAssigneeType.Asset;
            asset.AssignedUserId = userId;
            asset.AssignedLocationId = null;
            asset.AssignedLocation = location;
            asset.AssignedAssetId = null;
            asset.AssignedAsset = target;
            asset.CheckedOutAt = input.CheckedOut ?? _clock.UtcNow;
            asset.AwaitsConfirmation = false;
            if (location != null)
            {
                asset.Location = location;
            }

            var checkOut = Handover(InventoryEventType.CheckedOut);
            checkOut.AssigneeType = asset.AssigneeType;
            checkOut.AssignedUserId = userId;
            checkOut.AssignedLocation = location;
            checkOut.AssignedAsset = target;
            asset.Events.Add(checkOut);
            return true;

            // It happened in Snipe-IT, so it keeps that time, and the report doesn't say who did it.
            InventoryAssetEvent Handover(InventoryEventType eventType)
            {
                var isDated = input.CheckedOut <= _clock.UtcNow && (asset.Id == 0 || input.CheckedOut > holders.LastEvents.GetValueOrDefault(asset.Id));
                return isDated ? new InventoryAssetEvent { Type = eventType, Created = input.CheckedOut.Value } : Event(job, eventType);
            }
        }

        private InventoryAssetEvent Event(Job job, InventoryEventType type)
        {
            return new InventoryAssetEvent { Type = type, Created = _clock.UtcNow, ActorId = job.UserOrg.UserId };
        }

        private async Task<People> PeopleAsync(int organizationId)
        {
            var users = await _users
                .AsNoTracking()
                .Where(user => user.OrganizationId == organizationId)
                .Select(user => new { user.Id, user.Email, user.UserName, user.FirstName, user.LastName })
                .ToListAsync();
            return new People(users.Select(user => (user.Id, user.Email, user.UserName, user.FirstName, user.LastName)));
        }

        private sealed record Holders(
            IReadOnlyDictionary<string, InventoryAsset> ByTag,
            People People,
            HashSet<string> Offices,
            IReadOnlyDictionary<int, DateTime> LastEvents)
        {
            /// <summary>Tags of the deployed assets the report has no holder for.</summary>
            public List<string> Unknown { get; } = new List<string>();
        }

        private sealed class AssetInput
        {
            public string Tag { get; init; }

            public string Serial { get; set; }

            public string ModelName { get; init; }

            public string OrderNumber { get; init; }

            public string Notes { get; init; }

            public DateOnly? PurchaseDate { get; set; }

            public decimal? PurchaseCost { get; set; }

            public DateOnly? EolDate { get; set; }

            public int? WarrantyMonths { get; set; }

            public bool? IsRequestable { get; set; }

            public DateTime? CheckedOut { get; set; }

            public DateTime? Created { get; set; }

            public DateTime? Updated { get; set; }
        }

        private sealed class People
        {
            private readonly Dictionary<string, string> _byLogin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, HashSet<string>> _byMailbox = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, HashSet<string>> _byName = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            public People(IEnumerable<(string Id, string Email, string UserName, string FirstName, string LastName)> users)
            {
                foreach (var user in users)
                {
                    foreach (var login in new[] { user.Email, user.UserName }.Where(login => !string.IsNullOrWhiteSpace(login)))
                    {
                        _byLogin.TryAdd(login.Trim(), user.Id);
                        Add(_byMailbox, login.Trim().Split('@')[0], user.Id);
                    }

                    foreach (var name in new[] { $"{user.FirstName} {user.LastName}".Trim(), $"{user.LastName} {user.FirstName}".Trim() }.Where(name => name.Length > 0))
                    {
                        Add(_byName, name, user.Id);
                    }
                }
            }

            public string Find(string email, string userName, string fullName)
            {
                foreach (var login in new[] { email, userName, fullName })
                {
                    if (login != null && _byLogin.TryGetValue(login, out var id))
                    {
                        return id;
                    }
                }

                // Someone can have another domain in Snipe-IT, so the part before the @ is enough when only one person has it.
                return Only(_byMailbox, (email ?? userName)?.Split('@')[0]) ?? Only(_byName, fullName);
            }

            public bool IsAmbiguous(string fullName)
            {
                return fullName != null && _byName.TryGetValue(fullName, out var ids) && ids.Count > 1;
            }

            private static void Add(Dictionary<string, HashSet<string>> index, string key, string userId)
            {
                if (!index.TryGetValue(key, out var ids))
                {
                    ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    index[key] = ids;
                }

                ids.Add(userId);
            }

            private static string Only(Dictionary<string, HashSet<string>> index, string key)
            {
                return key != null && index.TryGetValue(key, out var ids) && ids.Count == 1 ? ids.First() : null;
            }
        }

        private sealed class Job
        {
            public Job(InventoryTable table, bool updateExisting, UserAndOrganizationDto userOrg)
            {
                Table = table;
                UpdateExisting = updateExisting;
                UserOrg = userOrg;
            }

            public InventoryTable Table { get; }

            public InventoryImportResultDto Result { get; } = new InventoryImportResultDto();

            public bool UpdateExisting { get; }

            public UserAndOrganizationDto UserOrg { get; }

            /// <summary>New assets that keep the dates from the report.</summary>
            public List<(InventoryAsset Asset, AssetInput Input)> Dated { get; } = new List<(InventoryAsset Asset, AssetInput Input)>();

            public bool TryDate(InventoryTableRow row, out DateOnly? date, params string[] columns)
            {
                date = null;
                var text = Table.Get(row, columns);
                if (text == null)
                {
                    return true;
                }

                if (!InventoryTable.TryDate(text, out var parsed))
                {
                    Skip(row, "dateInvalid", text);
                    return false;
                }

                date = parsed;
                return true;
            }

            public InventoryListEntry Entry(InventoryCatalog catalog, InventoryTableRow row, InventoryListKind kind, string column)
            {
                var name = Table.Get(row, column);
                if (name == null)
                {
                    return null;
                }

                if (name.Length > InventoryListEntry.MaxNameLength)
                {
                    Warn(row, "tooLong", name);
                    return null;
                }

                return Entry(catalog, kind, name);
            }

            public InventoryListEntry Entry(InventoryCatalog catalog, InventoryListKind kind, string name)
            {
                var (entry, isNew) = catalog.Entry(kind, name);
                if (isNew)
                {
                    Also(kind switch
                    {
                        InventoryListKind.Category => "categories",
                        InventoryListKind.Manufacturer => "manufacturers",
                        InventoryListKind.Supplier => "suppliers",
                        _ => "locations"
                    });
                }

                return entry;
            }

            public void Count(bool isNew, bool isChanged)
            {
                if (isNew)
                {
                    Result.Created++;
                }
                else if (isChanged)
                {
                    Result.Updated++;
                }
                else
                {
                    Result.Unchanged++;
                }
            }

            public void Also(string list, int count = 1)
            {
                Result.AlsoCreated[list] = (Result.AlsoCreated.TryGetValue(list, out var sum) ? sum : 0) + count;
            }

            public void Skip(InventoryTableRow row, string code, string value)
            {
                Result.Skipped++;
                Result.Issues.Add(new InventoryImportIssueDto { Row = row.Number, Code = code, Value = value, IsError = true });
            }

            public void Warn(InventoryTableRow row, string code, string value, int count = 1)
            {
                Result.Issues.Add(new InventoryImportIssueDto { Row = row?.Number, Code = code, Value = value, Count = count });
            }

            /// <summary>One line for all the rows with the same problem.</summary>
            public void WarnTogether(string code, string value)
            {
                var issue = Result.Issues.FirstOrDefault(known => known.Code == code && string.Equals(known.Value, value, StringComparison.OrdinalIgnoreCase));
                if (issue == null)
                {
                    Warn(null, code, value);
                }
                else
                {
                    issue.Count++;
                }
            }
        }
    }
}
