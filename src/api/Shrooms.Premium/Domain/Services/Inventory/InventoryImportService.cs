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
        private const string Categories = "categories";
        private const string Fieldsets = "fieldsets";
        private const string Fields = "fields";
        private const string Models = "models";
        private const string Assets = "assets";

        /// <summary>Each file can refer to records of the ones before it.</summary>
        private static readonly string[] Order = { Categories, Fieldsets, Fields, Models, Assets };

        private static readonly Regex ModelGap = new Regex(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Regex Integer = new Regex(@"\d+", RegexOptions.Compiled);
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

        public async Task<InventoryImportResultDto> ImportAsync(IReadOnlyList<InventoryImportSource> files, bool updateExisting, bool isPreview, UserAndOrganizationDto userOrg)
        {
            var result = new InventoryImportResultDto();
            var jobs = files.Select(source => Read(source, updateExisting, userOrg)).ToList();
            foreach (var job in jobs)
            {
                result.Files.Add(job.Report);
            }

            await using var transaction = await _assets.GetService<ICurrentDbContext>().Context.Database.BeginTransactionAsync();
            var catalog = await InventoryCatalog.LoadAsync(_uow, userOrg.OrganizationId);
            foreach (var job in jobs.Where(job => job.Report.Type != null).OrderBy(job => Array.IndexOf(Order, job.Report.Type)))
            {
                switch (job.Report.Type)
                {
                    case Categories:
                        ImportCategories(job, catalog);
                        break;
                    case Fieldsets:
                        ImportFieldsets(job, catalog);
                        break;
                    case Fields:
                        ImportFields(job, catalog);
                        break;
                    case Models:
                        ImportModels(job, catalog);
                        break;
                    default:
                        await ImportAssetsAsync(job, catalog);
                        break;
                }

                job.Report.IgnoredColumns = job.Table.UnreadHeaders.ToList();
                await InventoryRules.SaveAsync(_uow, userOrg.UserId, $"{job.Report.FileName} repeats a name, tag or serial that already exists");
            }

            ReportModelsWithoutCategory(jobs, catalog);

            result.IsSaved = !isPreview && jobs.All(job => job.Report.Type != null);
            if (result.IsSaved)
            {
                await transaction.CommitAsync();
            }
            else
            {
                await transaction.RollbackAsync();
            }

            return result;
        }

        private static Job Read(InventoryImportSource source, bool updateExisting, UserAndOrganizationDto userOrg)
        {
            var report = new InventoryImportFileDto { FileName = source.FileName };
            InventoryTable table = null;
            try
            {
                table = InventoryTable.Read(source.Content, source.FileName);
                report.Type = TypeOf(table);
                if (report.Type == null)
                {
                    report.Issues.Add(new InventoryImportIssueDto { Code = "unknownFile", IsError = true });
                }
            }
            catch (Exception e) when (e is ExcelReaderException or InvalidDataException)
            {
                report.Issues.Add(new InventoryImportIssueDto { Code = "unreadableFile", IsError = true });
            }

            return new Job(table, report, updateExisting, userOrg);
        }

        private static string TypeOf(InventoryTable table)
        {
            if (table.Has("assettag"))
            {
                return Assets;
            }

            if (!table.Has("name"))
            {
                return null;
            }

            if (table.Has("usedbymodels"))
            {
                return Fieldsets;
            }

            if (table.Has("element"))
            {
                return Fields;
            }

            if (table.Has("category"))
            {
                return Models;
            }

            return table.Has("type") && table.Has("sendemail", "acceptance", "usedefaulteula", "categorytype") ? Categories : null;
        }

        private static void ImportCategories(Job job, InventoryCatalog catalog)
        {
            foreach (var row in job.Table.Rows)
            {
                var name = job.Name(row, InventoryListEntry.MaxNameLength);
                var type = job.Table.Get(row, "type", "categorytype");
                if (name == null)
                {
                    continue;
                }

                if (type != null && !InventoryRules.SameName(type, "asset"))
                {
                    job.Skip(row, "notAssetCategory", $"{name} ({type})");
                    continue;
                }

                job.Count(catalog.Entry(InventoryListKind.Category, name).IsNew, false);
            }
        }

        private static void ImportFieldsets(Job job, InventoryCatalog catalog)
        {
            foreach (var row in job.Table.Rows)
            {
                var name = job.Name(row, InventoryFieldset.MaxNameLength);
                if (name == null)
                {
                    continue;
                }

                var isNew = !catalog.Fieldsets.TryGetValue(name, out var fieldset);
                fieldset ??= catalog.AddFieldset(name);

                var isChanged = false;
                foreach (var modelName in ModelGap.Split(job.Table.Get(row, "usedbymodels") ?? string.Empty).Where(text => text.Length > 0))
                {
                    if (modelName.Length > InventoryModel.MaxNameLength)
                    {
                        job.Warn(row, "tooLong", modelName);
                        continue;
                    }

                    var model = catalog.Models.GetValueOrDefault(modelName);
                    if (model == null)
                    {
                        model = catalog.AddModel(modelName);
                        job.Also("models");
                        job.NewModels.Add(model);
                    }

                    if (model.Fieldset != fieldset && (model.Fieldset == null || job.UpdateExisting))
                    {
                        model.Fieldset = fieldset;
                        isChanged = true;
                    }
                }

                job.Count(isNew, isChanged);
            }
        }

        private static void ImportFields(Job job, InventoryCatalog catalog)
        {
            var withoutOptions = new List<string>();
            foreach (var row in job.Table.Rows)
            {
                var name = job.Name(row, InventoryField.MaxNameLength);
                if (name == null)
                {
                    continue;
                }

                var element = ElementOf(job.Table.Get(row, "element"));
                var helpText = job.Table.Get(row, "helptext");
                if (helpText?.Length > InventoryField.MaxHelpTextLength)
                {
                    job.Warn(row, "tooLong", helpText);
                    helpText = null;
                }

                var isChanged = false;
                var isNew = !catalog.Fields.TryGetValue(name, out var field);
                if (isNew)
                {
                    field = catalog.AddField(name);
                    field.Element = element;
                }
                else if (field.Element != element)
                {
                    job.Warn(row, "fieldTypeKept", name);
                }

                if (helpText != null && field.HelpText != helpText && (field.HelpText == null || job.UpdateExisting))
                {
                    field.HelpText = helpText;
                    isChanged = true;
                }

                if (field.Element != InventoryFieldElement.Text && field.Options == null)
                {
                    withoutOptions.Add(name);
                }

                var fieldsetText = job.Table.Get(row, "fieldsets");
                var fieldsets = catalog.SplitFieldsets(fieldsetText ?? string.Empty);
                if (fieldsets == null)
                {
                    job.Warn(row, "fieldsetUnknown", fieldsetText);
                    fieldsets = new List<InventoryFieldset>();
                }

                foreach (var fieldset in fieldsets.Where(set => !Contains(set, field)))
                {
                    fieldset.Fields.Add(new InventoryFieldsetField
                    {
                        Field = field,
                        Position = fieldset.Fields.Count == 0 ? 0 : fieldset.Fields.Max(existing => existing.Position) + 1
                    });
                    isChanged = true;
                }

                job.Count(isNew, isChanged);
            }

            if (withoutOptions.Count > 0)
            {
                job.Warn(null, "fieldsWithoutOptions", string.Join(", ", withoutOptions));
            }
        }

        private static void ImportModels(Job job, InventoryCatalog catalog)
        {
            foreach (var row in job.Table.Rows)
            {
                // The export ends with a totals row, which has no name.
                var name = job.Name(row, InventoryModel.MaxNameLength);
                if (name == null)
                {
                    continue;
                }

                var isNew = !catalog.Models.TryGetValue(name, out var model);
                if (isNew)
                {
                    model = catalog.AddModel(name);
                    job.NewModels.Add(model);
                }

                var isChanged = FillModel(job, catalog, row, model);
                var fieldsetName = job.Table.Get(row, "fieldset");
                if (fieldsetName != null && model.Fieldset == null)
                {
                    if (catalog.Fieldsets.TryGetValue(fieldsetName, out var fieldset))
                    {
                        model.Fieldset = fieldset;
                        isChanged = true;
                    }
                    else
                    {
                        job.Warn(row, "fieldsetUnknown", fieldsetName);
                    }
                }

                job.Count(isNew, isChanged);
            }
        }

        private static bool FillModel(Job job, InventoryCatalog catalog, InventoryTableRow row, InventoryModel model)
        {
            var isChanged = false;
            var category = job.Entry(catalog, row, InventoryListKind.Category, "category");
            if (category != null && model.Category != category && (model.Category == null || (job.UpdateExisting && job.Report.Type == Models)))
            {
                model.Category = category;
                isChanged = true;
            }

            var manufacturer = job.Entry(catalog, row, InventoryListKind.Manufacturer, "manufacturer");
            if (manufacturer != null && model.ManufacturerId == null && model.Manufacturer == null)
            {
                model.Manufacturer = manufacturer;
                isChanged = true;
            }

            var number = job.Table.Get(row, "modelnumber", "modelno");
            if (number != null && number.Length <= InventoryModel.MaxModelNumberLength && model.ModelNumber == null)
            {
                model.ModelNumber = number;
                isChanged = true;
            }

            return isChanged;
        }

        private static bool Contains(InventoryFieldset fieldset, InventoryField field)
        {
            return fieldset.Fields.Any(row => row.Field == field || (field.Id != 0 && row.FieldId == field.Id));
        }

        private static InventoryFieldElement ElementOf(string text)
        {
            return text?.ToLowerInvariant() switch
            {
                "listbox" or "radio" => InventoryFieldElement.List,
                "checkbox" => InventoryFieldElement.Checkbox,
                _ => InventoryFieldElement.Text
            };
        }

        private static void ReportModelsWithoutCategory(IEnumerable<Job> jobs, InventoryCatalog catalog)
        {
            foreach (var job in jobs)
            {
                var count = job.NewModels.Count(model => model.Category == null);
                if (count > 0)
                {
                    job.Warn(null, "modelsWithoutCategory", count.ToString(CultureInfo.InvariantCulture));
                }
            }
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
            var fieldColumns = catalog.Fields.Values
                .Where(field => job.Table.Has(InventoryTable.Key(field.Name)) && !AssetColumns.Reserved.Contains(InventoryTable.Key(field.Name)))
                .ToList();
            var notOnModel = new SortedDictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assignments = new List<(InventoryTableRow Row, AssetInput Input, InventoryAsset Asset, bool IsNew, List<InventoryChangeDto> Changes)>();

            foreach (var row in job.Table.Rows)
            {
                var input = ReadAsset(job, row);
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
                    job.Skip(row, "tagExists", input.Tag);
                    continue;
                }

                if (input.Serial != null && serials.TryGetValue(input.Serial, out var owner) && owner != asset)
                {
                    job.Skip(row, "serialTaken", $"{input.Serial} ({owner.AssetTag})");
                    continue;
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
                Apply(job, catalog, row, asset, input, changes);
                foreach (var field in fieldColumns)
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
                    asset.Events.Add(Event(job, InventoryEventType.Created));
                }

                var isAssigned = Assign(job, catalog, row, input, asset, byTag, people);
                if (!isNew && changes.Count > 0)
                {
                    var updated = Event(job, InventoryEventType.Updated);
                    updated.Changes = JsonConvert.SerializeObject(changes);
                    asset.Events.Add(updated);
                }

                job.Count(isNew, changes.Count > 0 || isAssigned);
            }

            foreach (var (field, count) in notOnModel)
            {
                job.Warn(null, "fieldNotOnModel", $"{field} ({count})");
            }
        }

        private static AssetInput ReadAsset(Job job, InventoryTableRow row)
        {
            var table = job.Table;
            var tag = table.Get(row, "assettag");
            var input = new AssetInput
            {
                Tag = tag,
                Serial = table.Get(row, "serial", "serialnumber"),
                ModelName = table.Get(row, "model", "modelname", "assetmodel"),
                OrderNumber = table.Get(row, "ordernumber"),
                Notes = table.Get(row, "notes", "assetnotes")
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

            if (!job.TryDate(row, out var purchased, "purchasedate")
                || !job.TryDate(row, out var eol, "eoldate", "asseteoldate")
                || !job.TryDate(row, out var expected, "expectedcheckindate", "expectedcheckin")
                || !job.TryDate(row, out var checkedOut, "checkoutdate", "lastcheckout", "lastcheckoutdate"))
            {
                return null;
            }

            input.PurchaseDate = purchased;
            input.EolDate = eol;
            input.ExpectedCheckin = expected;
            input.CheckedOut = checkedOut;

            var cost = table.Get(row, "purchasecost", "cost");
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

            // Worked out from the purchase date and the warranty, so the column only has to count as read.
            table.Get(row, "warrantyexpires");
            return input;
        }

        private static void Apply(Job job, InventoryCatalog catalog, InventoryTableRow row, InventoryAsset asset, AssetInput input, List<InventoryChangeDto> changes)
        {
            if (input.ModelName != null)
            {
                var model = catalog.Models.GetValueOrDefault(input.ModelName);
                if (model == null)
                {
                    model = catalog.AddModel(input.ModelName);
                    job.Also("models");
                    job.NewModels.Add(model);
                }

                FillModel(job, catalog, row, model);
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

            var statusName = job.Table.Get(row, "status", "statuslabel");
            if (statusName != null && statusName.Length <= InventoryStatus.MaxNameLength)
            {
                var (status, isNew) = catalog.Status(statusName);
                if (isNew)
                {
                    job.Also("statuses");
                    job.Warn(row, "statusCreated", statusName);
                }

                if (asset.AssigneeType == null || status.Type == InventoryStatusType.Deployed)
                {
                    Set("status", asset.Status, status, value => value?.Name, value => asset.Status = value);
                }
                else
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

            SetEntry("company", InventoryListKind.Company, asset.CompanyId, value => asset.Company = value, "company");
            SetEntry("supplier", InventoryListKind.Supplier, asset.SupplierId, value => asset.Supplier = value, "supplier");
            SetEntry("location", InventoryListKind.Location, asset.LocationId, value => asset.Location = value, "location");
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
                    job.Also("options", added.Count);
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
            return catalog.Statuses.Values.Where(status => status.Type == type).OrderBy(status => status.Id).First();
        }

        private bool Assign(Job job, InventoryCatalog catalog, InventoryTableRow row, AssetInput input, InventoryAsset asset, IReadOnlyDictionary<string, InventoryAsset> byTag, People people)
        {
            var type = job.Table.Get(row, "checkouttype", "checkoutclass")?.ToLowerInvariant();
            var name = job.Table.Get(row, "checkedoutto", "assignedto", "checkoutto", "checkedouttofullname", "fullname");
            var email = job.Table.Get(row, "checkedouttoemail", "email");
            var userName = job.Table.Get(row, "checkedouttousername", "username");
            var fullName = $"{job.Table.Get(row, "checkedouttofirstname", "firstname")} {job.Table.Get(row, "checkedouttolastname", "lastname")}".Trim();
            var locationName = job.Table.Get(row, "checkoutlocation") ?? (type is null or "location" ? name : null);
            var tag = job.Table.Get(row, "checkoutasset") ?? (type is null or "asset" ? name : null);
            var who = email ?? userName ?? name ?? (fullName.Length > 0 ? fullName : null) ?? job.Table.Get(row, "checkoutlocation", "checkoutasset");
            if (who == null)
            {
                return false;
            }

            string userId = null;
            InventoryAsset target = null;
            InventoryListEntry location = null;
            if (type is null or "user")
            {
                userId = people.Find(email, userName, name ?? fullName);
            }

            if (userId == null && type is null or "location" && locationName != null)
            {
                location = type == "location" && locationName.Length <= InventoryListEntry.MaxNameLength
                    ? job.Entry(catalog, InventoryListKind.Location, locationName)
                    : catalog.FindEntry(InventoryListKind.Location, locationName);
            }

            if (userId == null && location == null && type is null or "asset" && tag != null)
            {
                target = byTag.GetValueOrDefault(tag) ?? byTag.GetValueOrDefault(tag.Split(' ')[0]);
            }

            if (target == asset)
            {
                target = null;
            }

            if (userId == null && location == null && target == null)
            {
                job.Warn(row, people.IsAmbiguous(name ?? fullName) ? "assigneeAmbiguous" : "assigneeNotFound", who);
                return false;
            }

            if (asset.AssigneeType != null)
            {
                if ((userId != null && string.Equals(asset.AssignedUserId, userId, StringComparison.OrdinalIgnoreCase))
                    || (location != null && location.Id != 0 && asset.AssignedLocationId == location.Id)
                    || (target != null && target.Id != 0 && asset.AssignedAssetId == target.Id))
                {
                    return false;
                }

                var checkedIn = Event(job, InventoryEventType.CheckedIn);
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
            asset.CheckedOutAt = input.CheckedOut?.ToDateTime(TimeOnly.MinValue) ?? _clock.UtcNow;
            asset.ExpectedCheckin = input.ExpectedCheckin;
            if (location != null)
            {
                asset.Location = location;
            }

            var checkOut = Event(job, InventoryEventType.CheckedOut);
            checkOut.AssigneeType = asset.AssigneeType;
            checkOut.AssignedUserId = userId;
            checkOut.AssignedLocation = location;
            checkOut.AssignedAsset = target;
            asset.Events.Add(checkOut);
            return true;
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

        private sealed class AssetInput
        {
            public string Tag { get; init; }

            public string Serial { get; init; }

            public string ModelName { get; init; }

            public string OrderNumber { get; init; }

            public string Notes { get; init; }

            public DateOnly? PurchaseDate { get; set; }

            public decimal? PurchaseCost { get; set; }

            public DateOnly? EolDate { get; set; }

            public int? WarrantyMonths { get; set; }

            public bool? IsRequestable { get; set; }

            public DateOnly? ExpectedCheckin { get; set; }

            public DateOnly? CheckedOut { get; set; }
        }

        private static class AssetColumns
        {
            /// <summary>Columns with a meaning of their own, which a custom field of the same name must not take over.</summary>
            public static readonly HashSet<string> Reserved = new HashSet<string>
            {
                "assettag", "serial", "serialnumber", "model", "modelname", "assetmodel", "modelnumber", "modelno", "category", "manufacturer",
                "company", "supplier", "status", "location", "defaultlocation", "notes", "assetnotes", "ordernumber", "purchasedate",
                "purchasecost", "eoldate", "warranty", "requestable"
            };
        }

        private sealed class People
        {
            private readonly Dictionary<string, string> _byLogin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, HashSet<string>> _byName = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            public People(IEnumerable<(string Id, string Email, string UserName, string FirstName, string LastName)> users)
            {
                foreach (var user in users)
                {
                    foreach (var login in new[] { user.Email, user.UserName }.Where(login => !string.IsNullOrWhiteSpace(login)))
                    {
                        _byLogin.TryAdd(login.Trim(), user.Id);
                    }

                    foreach (var name in new[] { $"{user.FirstName} {user.LastName}".Trim(), $"{user.LastName} {user.FirstName}".Trim() }.Where(name => name.Length > 0))
                    {
                        if (!_byName.TryGetValue(name, out var ids))
                        {
                            ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            _byName[name] = ids;
                        }

                        ids.Add(user.Id);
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

                return fullName != null && _byName.TryGetValue(fullName, out var ids) && ids.Count == 1 ? ids.First() : null;
            }

            public bool IsAmbiguous(string fullName)
            {
                return fullName != null && _byName.TryGetValue(fullName, out var ids) && ids.Count > 1;
            }
        }

        private sealed class Job
        {
            public Job(InventoryTable table, InventoryImportFileDto report, bool updateExisting, UserAndOrganizationDto userOrg)
            {
                Table = table;
                Report = report;
                UpdateExisting = updateExisting;
                UserOrg = userOrg;
            }

            public InventoryTable Table { get; }

            public InventoryImportFileDto Report { get; }

            public bool UpdateExisting { get; }

            public UserAndOrganizationDto UserOrg { get; }

            public List<InventoryModel> NewModels { get; } = new List<InventoryModel>();

            public string Name(InventoryTableRow row, int maxLength)
            {
                var name = Table.Get(row, "name");
                if (name?.Length > maxLength)
                {
                    Skip(row, "tooLong", name);
                    return null;
                }

                return name;
            }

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
                        InventoryListKind.Company => "companies",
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
                    Report.Created++;
                }
                else if (isChanged)
                {
                    Report.Updated++;
                }
                else
                {
                    Report.Unchanged++;
                }
            }

            public void Also(string list, int count = 1)
            {
                Report.AlsoCreated[list] = (Report.AlsoCreated.TryGetValue(list, out var sum) ? sum : 0) + count;
            }

            public void Skip(InventoryTableRow row, string code, string value)
            {
                Report.Skipped++;
                Report.Issues.Add(new InventoryImportIssueDto { Row = row.Number, Code = code, Value = value, IsError = true });
            }

            public void Warn(InventoryTableRow row, string code, string value)
            {
                Report.Issues.Add(new InventoryImportIssueDto { Row = row?.Number, Code = code, Value = value });
            }
        }
    }
}
