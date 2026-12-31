using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.ExcelGenerator;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Inventory;
using Shrooms.Infrastructure.ExcelGenerator;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;
using X.PagedList;
using X.PagedList.EF;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public class InventoryAssetService : IInventoryAssetService
    {
        private const int SearchLimit = 10;
        private const int HistoryLimit = 200;
        private const int SelectionLimit = 500;

        // In production people's names have a collation of their own, and SQL Server refuses to mix it with asset tags and locations.
        private const string DatabaseCollation = "DATABASE_DEFAULT";

        private static readonly Expression<Func<InventoryAsset, InventoryAssetRowDto>> ToRow = asset => new InventoryAssetRowDto
        {
            Id = asset.Id,
            AssetTag = asset.AssetTag,
            Serial = asset.Serial,
            PictureId = asset.PictureId,
            Model = new InventoryOptionDto { Id = asset.ModelId, Name = asset.Model.Name },
            Category = asset.Model.CategoryId == null ? null : new InventoryOptionDto { Id = asset.Model.CategoryId.Value, Name = asset.Model.Category.Name },
            Status = new InventoryStatusDto { Id = asset.StatusId, Name = asset.Status.Name, Type = asset.Status.Type },
            Assignee = asset.AssigneeType == null ? null : new InventoryAssigneeDto
            {
                Type = asset.AssigneeType.Value,
                Id = asset.AssignedUserId ?? (asset.AssignedAssetId ?? asset.AssignedLocationId).ToString(),
                Name = asset.AssigneeType == InventoryAssigneeType.User
                    ? EF.Functions.Collate(((asset.AssignedUser.FirstName ?? string.Empty) + " " + (asset.AssignedUser.LastName ?? string.Empty)).Trim(), DatabaseCollation)
                    : asset.AssigneeType == InventoryAssigneeType.Asset
                        ? asset.AssignedAsset.AssetTag + " (" + asset.AssignedAsset.Model.Name + ")"
                        : asset.AssignedLocation.Name,
                Email = asset.AssignedUser.Email,
                PictureId = asset.AssignedUser.PictureId,
                HasLeft = asset.AssignedUserId != null && asset.AssignedUser.IsDeleted
            },
            AwaitsConfirmation = asset.AwaitsConfirmation,
            Location = asset.LocationId == null ? null : new InventoryOptionDto { Id = asset.LocationId.Value, Name = asset.Location.Name },
            PurchaseDate = asset.PurchaseDate,
            WarrantyExpires = asset.WarrantyExpires
        };

        private readonly IUnitOfWork2 _uow;
        private readonly IExcelBuilderFactory _excelBuilderFactory;
        private readonly ISystemClock _clock;
        private readonly DbSet<InventoryAsset> _assets;
        private readonly DbSet<InventoryAssetValue> _values;
        private readonly DbSet<InventoryAssetEvent> _events;
        private readonly DbSet<InventoryModel> _models;
        private readonly DbSet<InventoryStatus> _statuses;
        private readonly DbSet<InventoryListEntry> _entries;
        private readonly DbSet<InventoryField> _fields;
        private readonly DbSet<InventoryFieldsetField> _fieldsetFields;
        private readonly DbSet<ApplicationUser> _users;

        public InventoryAssetService(IUnitOfWork2 uow, IExcelBuilderFactory excelBuilderFactory, ISystemClock clock)
        {
            _uow = uow;
            _excelBuilderFactory = excelBuilderFactory;
            _clock = clock;
            _assets = uow.GetDbSet<InventoryAsset>();
            _values = uow.GetDbSet<InventoryAssetValue>();
            _events = uow.GetDbSet<InventoryAssetEvent>();
            _models = uow.GetDbSet<InventoryModel>();
            _statuses = uow.GetDbSet<InventoryStatus>();
            _entries = uow.GetDbSet<InventoryListEntry>();
            _fields = uow.GetDbSet<InventoryField>();
            _fieldsetFields = uow.GetDbSet<InventoryFieldsetField>();
            _users = uow.GetDbSet<ApplicationUser>();
        }

        private DateOnly Today => DateOnly.FromDateTime(_clock.UtcNow);

        public async Task<IPagedList<InventoryAssetRowDto>> GetPageAsync(InventoryAssetArgsDto args, CancellationToken cancellationToken = default)
        {
            return await Sorted(Filtered(args), args)
                .Select(ToRow)
                .ToPagedListAsync(args.Page, args.PageSize, null, cancellationToken);
        }

        public async Task<IList<InventoryMyAssetDto>> GetMineAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var assets = await Assets(userOrg.OrganizationId)
                .Where(asset => asset.AssignedUserId == userOrg.UserId)
                .OrderByDescending(asset => asset.AwaitsConfirmation)
                .ThenByDescending(asset => asset.CheckedOutAt)
                .ThenBy(asset => asset.Id)
                .Select(asset => new
                {
                    asset.Model.FieldsetId,
                    Item = new InventoryMyAssetDto
                    {
                        Id = asset.Id,
                        AssetTag = asset.AssetTag,
                        Serial = asset.Serial,
                        PictureId = asset.PictureId,
                        ModelName = asset.Model.Name,
                        CategoryName = asset.Model.Category.Name,
                        ManufacturerName = asset.Model.Manufacturer.Name,
                        AwaitsConfirmation = asset.AwaitsConfirmation,
                        CheckedOutAt = asset.CheckedOutAt,
                        WarrantyExpires = asset.WarrantyExpires
                    }
                })
                .ToListAsync(cancellationToken);

            foreach (var asset in assets)
            {
                asset.Item.Values = (await ValuesAsync(asset.Item.Id, asset.FieldsetId, cancellationToken))
                    .Where(value => value.Value != null)
                    .ToList();
            }

            return assets.Select(asset => asset.Item).ToList();
        }

        public async Task<int> GetMyPendingCountAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            return await Assets(userOrg.OrganizationId)
                .CountAsync(asset => asset.AssignedUserId == userOrg.UserId && asset.AwaitsConfirmation, cancellationToken);
        }

        public async Task<InventoryAssetDto> GetAsync(int id, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var query = Assets(userOrg.OrganizationId).Where(asset => asset.Id == id);
            var row = await query.Select(ToRow).FirstOrDefaultAsync(cancellationToken) ?? throw NotFound("Asset");
            var more = await query
                .Select(asset => new
                {
                    asset.Model.ModelNumber,
                    asset.Model.FieldsetId,
                    asset.Model.DepreciationMonths,
                    asset.Model.ManufacturerId,
                    ManufacturerName = asset.Model.Manufacturer.Name,
                    SupportUrl = asset.Model.Manufacturer.Details,
                    asset.DefaultLocationId,
                    DefaultLocationName = asset.DefaultLocation.Name,
                    LocationAddress = asset.Location.Details,
                    asset.SupplierId,
                    SupplierName = asset.Supplier.Name,
                    asset.Notes,
                    asset.IsRequestable,
                    asset.OrderNumber,
                    asset.PurchaseCost,
                    asset.EolDate,
                    asset.WarrantyMonths,
                    asset.Created,
                    asset.Modified,
                    CheckoutCount = asset.Events.Count(row => row.Type == InventoryEventType.CheckedOut),
                    CheckinCount = asset.Events.Count(row => row.Type == InventoryEventType.CheckedIn)
                })
                .FirstAsync(cancellationToken);

            return new InventoryAssetDto
            {
                Id = row.Id,
                AssetTag = row.AssetTag,
                Serial = row.Serial,
                PictureId = row.PictureId,
                Model = row.Model,
                Category = row.Category,
                Status = row.Status,
                Assignee = row.Assignee,
                AwaitsConfirmation = row.AwaitsConfirmation,
                Location = row.Location,
                PurchaseDate = row.PurchaseDate,
                WarrantyExpires = row.WarrantyExpires,
                ModelNumber = more.ModelNumber,
                Manufacturer = Option(more.ManufacturerId, more.ManufacturerName),
                SupportUrl = SupportUrl(more.SupportUrl, row.Serial),
                DefaultLocation = Option(more.DefaultLocationId, more.DefaultLocationName),
                LocationAddress = more.LocationAddress,
                Supplier = Option(more.SupplierId, more.SupplierName),
                Notes = more.Notes,
                IsRequestable = more.IsRequestable,
                OrderNumber = more.OrderNumber,
                PurchaseCost = (double?)more.PurchaseCost,
                CurrentValue = InventoryRules.CurrentValue(more.PurchaseCost, row.PurchaseDate, more.DepreciationMonths, Today),
                EolDate = more.EolDate,
                WarrantyMonths = more.WarrantyMonths,
                DepreciationMonths = more.DepreciationMonths,
                FullyDepreciated = InventoryRules.WarrantyExpires(row.PurchaseDate, more.DepreciationMonths),
                Created = more.Created,
                Modified = more.Modified,
                CheckoutCount = more.CheckoutCount,
                CheckinCount = more.CheckinCount,
                Values = await ValuesAsync(id, more.FieldsetId, cancellationToken),
                AssignedAssets = await Assets(userOrg.OrganizationId)
                    .Where(asset => asset.AssignedAssetId == id)
                    .OrderBy(asset => asset.AssetTag)
                    .Select(ToRow)
                    .ToListAsync(cancellationToken)
            };
        }

        public async Task<IList<InventoryEventDto>> GetHistoryAsync(int id, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var events = await _events
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(row => row.AssetId == id && row.Asset.OrganizationId == userOrg.OrganizationId && !row.Asset.IsDeleted)
                .OrderByDescending(row => row.Created)
                .ThenByDescending(row => row.Id)
                .Take(HistoryLimit)
                .Select(row => new
                {
                    row.Changes,
                    Event = new InventoryEventDto
                    {
                        Id = row.Id,
                        Type = row.Type,
                        Created = row.Created,
                        ActorName = row.ActorId == null ? null : ((row.Actor.FirstName ?? string.Empty) + " " + (row.Actor.LastName ?? string.Empty)).Trim(),
                        Note = row.Note,
                        Assignee = row.AssigneeType == null ? null : new InventoryAssigneeDto
                        {
                            Type = row.AssigneeType.Value,
                            Id = row.AssignedUserId ?? (row.AssignedAssetId ?? row.AssignedLocationId).ToString(),
                            Name = row.AssigneeType == InventoryAssigneeType.User
                                ? EF.Functions.Collate(((row.AssignedUser.FirstName ?? string.Empty) + " " + (row.AssignedUser.LastName ?? string.Empty)).Trim(), DatabaseCollation)
                                : row.AssigneeType == InventoryAssigneeType.Asset
                                    ? row.AssignedAsset.AssetTag
                                    : row.AssignedLocation.Name,
                            HasLeft = row.AssignedUserId != null && row.AssignedUser.IsDeleted
                        }
                    }
                })
                .ToListAsync(cancellationToken);

            foreach (var row in events)
            {
                row.Event.Changes = row.Changes == null
                    ? new List<InventoryChangeDto>()
                    : JsonConvert.DeserializeObject<List<InventoryChangeDto>>(row.Changes);
            }

            return events.Select(row => row.Event).ToList();
        }

        public async Task<IList<InventoryOptionDto>> SearchAsync(string search, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var term = search?.Trim();
            if (string.IsNullOrEmpty(term))
            {
                return new List<InventoryOptionDto>();
            }

            return await Assets(userOrg.OrganizationId)
                .Where(asset => asset.AssetTag.Contains(term) || asset.Serial.Contains(term) || asset.Model.Name.Contains(term))
                .OrderBy(asset => asset.AssetTag)
                .Take(SearchLimit)
                .Select(asset => new InventoryOptionDto { Id = asset.Id, Name = asset.AssetTag + " (" + asset.Model.Name + ")" })
                .ToListAsync(cancellationToken);
        }

        public async Task<string> GetNextTagAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            // Deleted assets count too, so a tag already printed on a sticker is not handed out again.
            var tags = await _assets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(asset => asset.OrganizationId == userOrg.OrganizationId)
                .Select(asset => asset.AssetTag)
                .ToListAsync(cancellationToken);
            return InventoryRules.NextTag(tags);
        }

        public async Task<FileExportDto> ExportAsync(InventoryAssetArgsDto args, CancellationToken cancellationToken = default)
        {
            var fields = await _fields
                .AsNoTracking()
                .Where(field => field.OrganizationId == args.OrganizationId)
                .OrderBy(field => field.Name)
                .Select(field => new { field.Id, field.Name })
                .ToListAsync(cancellationToken);
            var assets = await Sorted(Filtered(args), args)
                .AsSplitQuery()
                .Select(asset => new
                {
                    asset.AssetTag,
                    asset.Serial,
                    ModelName = asset.Model.Name,
                    asset.Model.ModelNumber,
                    CategoryName = asset.Model.Category.Name,
                    ManufacturerName = asset.Model.Manufacturer.Name,
                    StatusName = asset.AwaitsConfirmation ? "Pending confirmation" : asset.Status.Name,
                    asset.AssigneeType,
                    UserName = ((asset.AssignedUser.FirstName ?? string.Empty) + " " + (asset.AssignedUser.LastName ?? string.Empty)).Trim(),
                    asset.AssignedUser.Email,
                    AssignedTag = asset.AssignedAsset.AssetTag,
                    AssignedLocationName = asset.AssignedLocation.Name,
                    asset.CheckedOutAt,
                    LocationName = asset.Location.Name,
                    DefaultLocationName = asset.DefaultLocation.Name,
                    SupplierName = asset.Supplier.Name,
                    asset.OrderNumber,
                    asset.PurchaseDate,
                    asset.PurchaseCost,
                    asset.WarrantyMonths,
                    asset.WarrantyExpires,
                    asset.EolDate,
                    asset.IsRequestable,
                    asset.Notes,
                    Values = asset.Values.Select(value => new { value.FieldId, value.Value }).ToList()
                })
                .ToListAsync(cancellationToken);

            var rows = new ExcelRowCollection(assets.Select(asset =>
            {
                var values = asset.Values.ToDictionary(value => value.FieldId, value => value.Value);
                var row = new ExcelRow();
                foreach (var value in new object[]
                         {
                             asset.AssetTag,
                             asset.Serial,
                             asset.ModelName,
                             asset.ModelNumber,
                             asset.CategoryName,
                             asset.ManufacturerName,
                             asset.StatusName,
                             asset.AssigneeType?.ToString(),
                             asset.AssigneeType switch
                             {
                                 InventoryAssigneeType.User => asset.UserName,
                                 InventoryAssigneeType.Asset => asset.AssignedTag,
                                 InventoryAssigneeType.Location => asset.AssignedLocationName,
                                 _ => null
                             },
                             asset.Email,
                             asset.CheckedOutAt == null ? null : InventoryRules.LocalDay(asset.CheckedOutAt.Value),
                             asset.LocationName,
                             asset.DefaultLocationName,
                             asset.SupplierName,
                             asset.OrderNumber,
                             asset.PurchaseDate,
                             asset.PurchaseCost,
                             asset.WarrantyMonths,
                             asset.WarrantyExpires,
                             asset.EolDate,
                             asset.IsRequestable ? "Yes" : "No",
                             asset.Notes
                         }.Concat(fields.Select(field => values.GetValueOrDefault(field.Id)?.Replace("\n", ", "))))
                {
                    row.Add(Cell(value));
                }

                return (IExcelRow)row;
            }).ToList());

            var builder = _excelBuilderFactory.GetBuilder();
            builder
                .AddWorksheet("Inventory")
                .AddHeader(new[]
                {
                    "Asset Tag", "Serial", "Model", "Model Number", "Category", "Manufacturer", "Status", "Checkout Type", "Checked Out To",
                    "Checked Out To: Email", "Checkout Date", "Location", "Default Location", "Supplier",
                    "Order Number", "Purchase Date", "Purchase Cost", "Warranty", "Warranty Expires", "EOL Date", "Requestable", "Notes"
                }.Concat(fields.Select(field => field.Name)))
                .AddRows(rows);

            return new FileExportDto(
                builder.Build(),
                FileExportName.Sanitize($"inventory {Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}", "inventory", ".xlsx"));
        }

        public async Task<int> CreateAsync(InventoryAssetInputDto input, UserAndOrganizationDto userOrg)
        {
            var asset = new InventoryAsset { OrganizationId = userOrg.OrganizationId };
            _assets.Add(asset);
            await ApplyAsync(asset, input, userOrg);

            var now = _clock.UtcNow;
            asset.Events.Add(new InventoryAssetEvent { Type = InventoryEventType.Created, Created = now, ActorId = userOrg.UserId });
            if (input.Assignee != null)
            {
                await AssignAsync(asset, input.Assignee, userOrg);
                asset.Events.Add(AssignmentEvent(asset, InventoryEventType.CheckedOut, null, userOrg));
            }

            await SaveAsync(asset, userOrg);
            return asset.Id;
        }

        public async Task UpdateAsync(int id, InventoryAssetInputDto input, UserAndOrganizationDto userOrg)
        {
            var asset = await TrackedAsync(id, userOrg);
            var before = await SnapshotAsync(asset);
            await ApplyAsync(asset, input, userOrg);

            var after = await SnapshotAsync(asset);
            var changes = after
                .Where(row => before.GetValueOrDefault(row.Key) != row.Value)
                .Select(row => new InventoryChangeDto { Field = row.Key.Field, IsCustom = row.Key.IsCustom, From = before.GetValueOrDefault(row.Key), To = row.Value })
                .Concat(before
                    .Where(row => row.Value != null && !after.ContainsKey(row.Key))
                    .Select(row => new InventoryChangeDto { Field = row.Key.Field, IsCustom = row.Key.IsCustom, From = row.Value }))
                .ToList();
            if (changes.Count == 0)
            {
                return;
            }

            asset.Events.Add(new InventoryAssetEvent
            {
                Type = InventoryEventType.Updated,
                Created = _clock.UtcNow,
                ActorId = userOrg.UserId,
                Changes = JsonConvert.SerializeObject(changes)
            });
            await SaveAsync(asset, userOrg);
        }

        public async Task DeleteAsync(int id, UserAndOrganizationDto userOrg)
        {
            var asset = await TrackedAsync(id, userOrg);
            var holding = await _assets.CountAsync(other => other.AssignedAssetId == id);
            if (holding > 0)
            {
                throw new ValidationException(ErrorCodes.InventoryInUse, $"Check in the {holding} item(s) that are checked out to {asset.AssetTag} first");
            }

            if (asset.AssigneeType != null)
            {
                asset.Events.Add(AssignmentEvent(asset, InventoryEventType.CheckedIn, null, userOrg));
                ClearAssignment(asset);
            }

            asset.IsDeleted = true;
            await SaveAsync(asset, userOrg);
        }

        public async Task CheckOutAsync(InventoryCheckOutDto input, UserAndOrganizationDto userOrg)
        {
            if (input.Assignee == null)
            {
                throw Invalid("Choose who or where to check the asset out to");
            }

            var assets = await TrackedAsync(input.AssetIds, userOrg);
            var deployed = await StatusForAsync(input.StatusId, InventoryStatusType.Deployed, userOrg);
            foreach (var asset in assets)
            {
                if (asset.AssigneeType != null)
                {
                    throw new ValidationException(ErrorCodes.InventoryNotAssignable, $"{asset.AssetTag} is already checked out. Check it in first");
                }

                if (asset.Status.Type is not (InventoryStatusType.Ready or InventoryStatusType.Deployed))
                {
                    throw new ValidationException(ErrorCodes.InventoryNotAssignable, $"{asset.AssetTag} has the status \"{asset.Status.Name}\", so it can't be checked out");
                }

                if (input.StatusId.HasValue || asset.Status.Type != InventoryStatusType.Deployed)
                {
                    asset.Status = deployed;
                    asset.StatusId = deployed.Id;
                }

                await AssignAsync(asset, input.Assignee, userOrg);
                asset.Events.Add(AssignmentEvent(asset, InventoryEventType.CheckedOut, Note(input.Note), userOrg));
            }

            await SaveAsync(assets[0], userOrg);
        }

        public async Task ConfirmAsync(int id, UserAndOrganizationDto userOrg)
        {
            var asset = await _assets
                .FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id && row.AssignedUserId == userOrg.UserId)
                ?? throw new ValidationException(ErrorCodes.InventoryNotFound, "This item is no longer checked out to you");
            if (!asset.AwaitsConfirmation)
            {
                return;
            }

            asset.AwaitsConfirmation = false;
            asset.Events.Add(AssignmentEvent(asset, InventoryEventType.Confirmed, null, userOrg));
            await SaveAsync(asset, userOrg);
        }

        public async Task CheckInAsync(InventoryCheckInDto input, UserAndOrganizationDto userOrg)
        {
            var assets = await TrackedAsync(input.AssetIds, userOrg);
            var status = await StatusForAsync(input.StatusId, InventoryStatusType.Ready, userOrg);
            if (status.Type == InventoryStatusType.Deployed)
            {
                throw Invalid("Choose a status for an asset nobody holds");
            }

            await ThrowIfEntryMissingAsync(input.LocationId, InventoryListKind.Location, "Location", userOrg);
            foreach (var asset in assets)
            {
                if (asset.AssigneeType == null)
                {
                    throw new ValidationException(ErrorCodes.InventoryNotAssignable, $"{asset.AssetTag} is not checked out");
                }

                asset.Events.Add(AssignmentEvent(asset, InventoryEventType.CheckedIn, Note(input.Note), userOrg));
                ClearAssignment(asset);
                asset.StatusId = status.Id;
                asset.LocationId = input.LocationId ?? asset.DefaultLocationId ?? asset.LocationId;
            }

            await SaveAsync(assets[0], userOrg);
        }

        public async Task AddNoteAsync(int id, string note, UserAndOrganizationDto userOrg)
        {
            var text = Note(note) ?? throw Invalid("Note is required");
            var asset = await TrackedAsync(id, userOrg);
            _events.Add(new InventoryAssetEvent
            {
                AssetId = asset.Id,
                Type = InventoryEventType.Note,
                Created = _clock.UtcNow,
                ActorId = userOrg.UserId,
                Note = text
            });
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        private static string Note(string note)
        {
            return InventoryRules.OptionalText(note, InventoryAssetEvent.MaxNoteLength, "Note");
        }

        private static ExcelColumn Cell(object value)
        {
            return value switch
            {
                DateOnly date => new ExcelColumn { Value = date.ToDateTime(TimeOnly.MinValue), Format = ExcelWorksheetBuilderConstants.DateWithoutTimeFormat },
                decimal cost => new ExcelColumn { Value = cost, Format = ExcelWorksheetBuilderConstants.DecimalFormat },
                _ => new ExcelColumn { Value = value }
            };
        }

        private static InventoryOptionDto Option(int? id, string name)
        {
            return id.HasValue ? new InventoryOptionDto { Id = id.Value, Name = name } : null;
        }

        private static string SupportUrl(string template, string serial)
        {
            if (template == null || !template.Contains("{serial}", StringComparison.OrdinalIgnoreCase))
            {
                return template;
            }

            return serial == null ? null : template.Replace("{serial}", Uri.EscapeDataString(serial), StringComparison.OrdinalIgnoreCase);
        }

        private static void ClearAssignment(InventoryAsset asset)
        {
            asset.AssigneeType = null;
            asset.AssignedUserId = null;
            asset.AssignedAssetId = null;
            asset.AssignedLocationId = null;
            asset.CheckedOutAt = null;
            asset.AwaitsConfirmation = false;
        }

        private static IQueryable<InventoryAsset> Sorted(IQueryable<InventoryAsset> query, InventoryAssetArgsDto args)
        {
            var descending = string.Equals(args.Dir, "desc", StringComparison.OrdinalIgnoreCase);
            return args.Sort switch
            {
                "tag" => By(asset => asset.AssetTag),
                "model" => By(asset => asset.Model.Name),
                "category" => By(asset => asset.Model.Category.Name),
                "status" => By(asset => asset.AwaitsConfirmation ? string.Empty : asset.Status.Name),
                "assignee" => By(asset => EF.Functions.Collate(asset.AssignedUser.FirstName + " " + asset.AssignedUser.LastName, DatabaseCollation) ?? asset.AssignedAsset.AssetTag ?? asset.AssignedLocation.Name),
                "location" => By(asset => asset.Location.Name),
                "purchased" => By(asset => asset.PurchaseDate),

                // Assets without a warranty come last either way, so the soonest to run out are on top.
                "warranty" => descending
                    ? query.OrderBy(asset => asset.WarrantyExpires == null).ThenByDescending(asset => asset.WarrantyExpires).ThenBy(asset => asset.Id)
                    : query.OrderBy(asset => asset.WarrantyExpires == null).ThenBy(asset => asset.WarrantyExpires).ThenBy(asset => asset.Id),
                _ => query.OrderByDescending(asset => asset.Created).ThenByDescending(asset => asset.Id)
            };

            IQueryable<InventoryAsset> By<TKey>(Expression<Func<InventoryAsset, TKey>> key)
            {
                return descending
                    ? query.OrderByDescending(key).ThenBy(asset => asset.Id)
                    : query.OrderBy(key).ThenBy(asset => asset.Id);
            }
        }

        /// <summary>Filters are off so an asset still shows who holds it after that person has left.</summary>
        private IQueryable<InventoryAsset> Assets(int organizationId)
        {
            return _assets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(asset => asset.OrganizationId == organizationId && !asset.IsDeleted);
        }

        private IQueryable<InventoryAsset> Filtered(InventoryAssetArgsDto args)
        {
            var query = Assets(args.OrganizationId);
            if (args.StatusId.HasValue)
            {
                query = query.Where(asset => asset.StatusId == args.StatusId && !asset.AwaitsConfirmation);
            }
            else
            {
                query = query.Where(asset => asset.Status.Type != InventoryStatusType.Archived);
            }

            if (args.AwaitsConfirmation)
            {
                query = query.Where(asset => asset.AwaitsConfirmation);
            }

            if (args.CategoryId.HasValue)
            {
                query = query.Where(asset => asset.Model.CategoryId == args.CategoryId);
            }

            if (args.LocationId.HasValue)
            {
                query = query.Where(asset => asset.LocationId == args.LocationId);
            }

            if (!string.IsNullOrWhiteSpace(args.AssignedUserId))
            {
                query = query.Where(asset => asset.AssignedUserId == args.AssignedUserId);
            }

            var today = Today;
            if (args.Warranty == "expired")
            {
                query = query.Where(asset => asset.WarrantyExpires < today);
            }
            else if (args.Warranty == "expiring")
            {
                var until = today.AddDays(InventoryRules.WarrantyNoticeDays);
                query = query.Where(asset => asset.WarrantyExpires >= today && asset.WarrantyExpires <= until);
            }

            var term = args.Search?.Trim();
            if (!string.IsNullOrEmpty(term))
            {
                query = query.Where(asset =>
                    asset.AssetTag.Contains(term)
                    || asset.Serial.Contains(term)
                    || asset.Model.Name.Contains(term)
                    || asset.OrderNumber.Contains(term)
                    || asset.Notes.Contains(term)
                    || asset.AssignedLocation.Name.Contains(term)
                    || asset.AssignedAsset.AssetTag.Contains(term)
                    || asset.AssignedUser.Email.Contains(term)
                    || ((asset.AssignedUser.FirstName ?? string.Empty) + " " + (asset.AssignedUser.LastName ?? string.Empty)).Contains(term)
                    || ((asset.AssignedUser.LastName ?? string.Empty) + " " + (asset.AssignedUser.FirstName ?? string.Empty)).Contains(term));
            }

            return query;
        }

        private async Task<IList<InventoryFieldValueDto>> ValuesAsync(int assetId, int? fieldsetId, CancellationToken cancellationToken)
        {
            return await _fieldsetFields
                .AsNoTracking()
                .Where(row => row.FieldsetId == fieldsetId)
                .OrderBy(row => row.Position)
                .Select(row => new InventoryFieldValueDto
                {
                    FieldId = row.FieldId,
                    Name = row.Field.Name,
                    Value = _values.Where(value => value.AssetId == assetId && value.FieldId == row.FieldId).Select(value => value.Value).FirstOrDefault()
                })
                .ToListAsync(cancellationToken);
        }

        private async Task<InventoryAsset> TrackedAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _assets
                .Include(asset => asset.Status)
                .Include(asset => asset.Values)
                .FirstOrDefaultAsync(asset => asset.OrganizationId == userOrg.OrganizationId && asset.Id == id) ?? throw NotFound("Asset");
        }

        private async Task<IList<InventoryAsset>> TrackedAsync(IList<int> ids, UserAndOrganizationDto userOrg)
        {
            var wanted = ids?.Distinct().ToList() ?? new List<int>();
            if (wanted.Count is 0 or > SelectionLimit)
            {
                throw Invalid($"Choose from 1 to {SelectionLimit} assets");
            }

            var assets = await _assets
                .Include(asset => asset.Status)
                .Where(asset => asset.OrganizationId == userOrg.OrganizationId && wanted.Contains(asset.Id))
                .OrderBy(asset => asset.AssetTag)
                .ToListAsync();
            return assets.Count == wanted.Count ? assets : throw NotFound("Asset");
        }

        private async Task ApplyAsync(InventoryAsset asset, InventoryAssetInputDto input, UserAndOrganizationDto userOrg)
        {
            var tag = InventoryRules.RequiredText(input.AssetTag, InventoryAsset.MaxTagLength, "Asset tag");
            var serial = InventoryRules.OptionalText(input.Serial, InventoryAsset.MaxSerialLength, "Serial");
            await ThrowIfTakenAsync(asset.Id, tag, serial, userOrg);

            var model = await _models
                .FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == input.ModelId) ?? throw NotFound("Model");
            var status = await _statuses
                .FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == input.StatusId) ?? throw NotFound("Status");
            if (asset.AssigneeType != null && status.Type != InventoryStatusType.Deployed)
            {
                throw new ValidationException(ErrorCodes.InventoryNotAssignable, $"{tag} is checked out. Check it in to change its status to \"{status.Name}\"");
            }

            await ThrowIfEntryMissingAsync(input.SupplierId, InventoryListKind.Supplier, "Supplier", userOrg);
            await ThrowIfEntryMissingAsync(input.LocationId, InventoryListKind.Location, "Location", userOrg);
            await ThrowIfEntryMissingAsync(input.DefaultLocationId, InventoryListKind.Location, "Default location", userOrg);

            if (input.WarrantyMonths is < 0 or > InventoryAsset.MaxMonths)
            {
                throw Invalid($"Warranty must be between 0 and {InventoryAsset.MaxMonths} months");
            }

            if (input.PurchaseCost is < 0 or > 1_000_000_000)
            {
                throw Invalid("Purchase cost is out of range");
            }

            await ApplyValuesAsync(asset, model, input.Values ?? new List<InventoryFieldValueInputDto>());

            asset.AssetTag = tag;
            asset.Serial = serial;
            asset.Model = model;
            asset.ModelId = model.Id;
            asset.Status = status;
            asset.StatusId = status.Id;
            asset.SupplierId = input.SupplierId;
            asset.LocationId = input.LocationId;
            asset.DefaultLocationId = input.DefaultLocationId;
            asset.Notes = InventoryRules.OptionalText(input.Notes, InventoryAsset.MaxNotesLength, "Notes");
            asset.IsRequestable = input.IsRequestable;
            asset.PictureId = InventoryRules.OptionalText(input.PictureId, 200, "Picture");
            asset.OrderNumber = InventoryRules.OptionalText(input.OrderNumber, InventoryAsset.MaxOrderNumberLength, "Order number");
            asset.PurchaseDate = input.PurchaseDate;
            asset.PurchaseCost = input.PurchaseCost.HasValue ? Math.Round(input.PurchaseCost.Value, 2) : null;
            asset.EolDate = input.EolDate;
            asset.WarrantyMonths = input.WarrantyMonths > 0 ? input.WarrantyMonths : null;
            asset.WarrantyExpires = InventoryRules.WarrantyExpires(asset.PurchaseDate, asset.WarrantyMonths);
        }

        private async Task ApplyValuesAsync(InventoryAsset asset, InventoryModel model, IList<InventoryFieldValueInputDto> input)
        {
            var fields = await _fieldsetFields
                .Where(row => row.FieldsetId == model.FieldsetId)
                .Select(row => row.Field)
                .ToListAsync();

            // Another model can have other fields; the values of the old ones would only linger unseen.
            if (asset.Id != 0 && asset.ModelId != model.Id)
            {
                foreach (var stale in asset.Values.Where(value => fields.All(field => field.Id != value.FieldId)).ToList())
                {
                    asset.Values.Remove(stale);
                }
            }

            foreach (var field in fields)
            {
                var current = asset.Values.FirstOrDefault(value => value.FieldId == field.Id);
                var text = field.Element == InventoryFieldElement.Checkbox
                    ? InventoryRules.JoinLines(new[] { input.FirstOrDefault(value => value.FieldId == field.Id)?.Value })
                    : input.FirstOrDefault(value => value.FieldId == field.Id)?.Value;
                text = InventoryRules.OptionalText(text, InventoryAssetValue.MaxValueLength, field.Name);
                if (text == current?.Value)
                {
                    continue;
                }

                ThrowIfNotAnOption(field, text, current?.Value);
                if (text == null)
                {
                    asset.Values.Remove(current);
                }
                else if (current == null)
                {
                    asset.Values.Add(new InventoryAssetValue { FieldId = field.Id, Field = field, Value = text });
                }
                else
                {
                    current.Value = text;
                }
            }
        }

        private static void ThrowIfNotAnOption(InventoryField field, string text, string current)
        {
            if (text == null || field.Element == InventoryFieldElement.Text)
            {
                return;
            }

            // A choice removed from the field since stays valid on the assets that already had it.
            var allowed = InventoryRules.SplitLines(field.Options).Concat(InventoryRules.SplitLines(current)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknown = InventoryRules.SplitLines(text).FirstOrDefault(choice => !allowed.Contains(choice));
            if (unknown != null)
            {
                throw Invalid($"\"{unknown}\" is not a choice of {field.Name}");
            }
        }

        private async Task AssignAsync(InventoryAsset asset, InventoryAssigneeInputDto assignee, UserAndOrganizationDto userOrg)
        {
            if (asset.Status.Type != InventoryStatusType.Deployed)
            {
                throw new ValidationException(ErrorCodes.InventoryNotAssignable, $"An asset with the status \"{asset.Status.Name}\" can't be checked out");
            }

            switch (assignee.Type)
            {
                case InventoryAssigneeType.User:
                    asset.AssignedUserId = await _users
                        .Where(user => user.OrganizationId == userOrg.OrganizationId && user.Id == assignee.Id)
                        .Select(user => user.Id)
                        .FirstOrDefaultAsync() ?? throw NotFound("User");
                    break;
                case InventoryAssigneeType.Asset:
                    var target = await TargetAssetAsync(asset, Number(assignee.Id), userOrg);
                    asset.AssignedAssetId = target.Id;
                    asset.LocationId = target.LocationId ?? asset.LocationId;
                    break;
                case InventoryAssigneeType.Location:
                    var locationId = Number(assignee.Id);
                    await ThrowIfEntryMissingAsync(locationId, InventoryListKind.Location, "Location", userOrg);
                    asset.AssignedLocationId = locationId;
                    asset.LocationId = locationId;
                    break;
                default:
                    throw Invalid("Choose who or where to check the asset out to");
            }

            asset.AssigneeType = assignee.Type;
            asset.CheckedOutAt = _clock.UtcNow;
            asset.AwaitsConfirmation = assignee.Type == InventoryAssigneeType.User;
        }

        private async Task<InventoryAsset> TargetAssetAsync(InventoryAsset asset, int targetId, UserAndOrganizationDto userOrg)
        {
            var target = await _assets
                .AsNoTracking()
                .FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == targetId) ?? throw NotFound("Asset");

            var seen = new HashSet<int>();
            for (int? next = target.Id; next.HasValue && seen.Add(next.Value);)
            {
                if (next == asset.Id)
                {
                    throw Invalid("An asset can't be checked out to itself or to something it already holds");
                }

                next = await _assets.Where(row => row.Id == next).Select(row => row.AssignedAssetId).FirstOrDefaultAsync();
            }

            return target;
        }

        private InventoryAssetEvent AssignmentEvent(InventoryAsset asset, InventoryEventType type, string note, UserAndOrganizationDto userOrg)
        {
            return new InventoryAssetEvent
            {
                Type = type,
                Created = _clock.UtcNow,
                ActorId = userOrg.UserId,
                Note = note,
                AssigneeType = asset.AssigneeType,
                AssignedUserId = asset.AssignedUserId,
                AssignedAssetId = asset.AssignedAssetId,
                AssignedLocationId = asset.AssignedLocationId
            };
        }

        /// <summary>The chosen status, or else the first of the wanted type.</summary>
        private async Task<InventoryStatus> StatusForAsync(int? statusId, InventoryStatusType type, UserAndOrganizationDto userOrg)
        {
            if (statusId.HasValue)
            {
                return await _statuses
                    .FirstOrDefaultAsync(status => status.OrganizationId == userOrg.OrganizationId && status.Id == statusId) ?? throw NotFound("Status");
            }

            return await _statuses
                .Where(status => status.OrganizationId == userOrg.OrganizationId && status.Type == type)
                .OrderBy(status => status.Id)
                .FirstOrDefaultAsync() ?? throw NotFound("Status");
        }

        private async Task<Dictionary<(string Field, bool IsCustom), string>> SnapshotAsync(InventoryAsset asset)
        {
            var ids = new[] { asset.SupplierId, asset.LocationId, asset.DefaultLocationId };
            var names = await _entries.Where(entry => ids.Contains(entry.Id)).ToDictionaryAsync(entry => entry.Id, entry => entry.Name);
            var modelName = await _models.Where(model => model.Id == asset.ModelId).Select(model => model.Name).FirstOrDefaultAsync();
            var fieldIds = asset.Values.Select(value => value.FieldId).ToList();
            var fields = await _fields.Where(field => fieldIds.Contains(field.Id)).ToDictionaryAsync(field => field.Id, field => field.Name);

            var snapshot = new Dictionary<(string Field, bool IsCustom), string>
            {
                [("assetTag", false)] = asset.AssetTag,
                [("serial", false)] = asset.Serial,
                [("model", false)] = modelName,
                [("status", false)] = asset.Status.Name,
                [("location", false)] = Name(asset.LocationId),
                [("defaultLocation", false)] = Name(asset.DefaultLocationId),
                [("notes", false)] = asset.Notes,
                [("requestable", false)] = asset.IsRequestable ? "yes" : "no",
                [("picture", false)] = asset.PictureId,
                [("orderNumber", false)] = asset.OrderNumber,
                [("purchaseDate", false)] = Day(asset.PurchaseDate),
                [("purchaseCost", false)] = asset.PurchaseCost?.ToString("0.00", CultureInfo.InvariantCulture),
                [("supplier", false)] = Name(asset.SupplierId),
                [("eolDate", false)] = Day(asset.EolDate),
                [("warrantyMonths", false)] = asset.WarrantyMonths?.ToString(CultureInfo.InvariantCulture)
            };
            foreach (var value in asset.Values.Where(value => fields.ContainsKey(value.FieldId)))
            {
                snapshot[(fields[value.FieldId], true)] = value.Value.Replace("\n", ", ");
            }

            return snapshot;

            string Name(int? id) => id.HasValue ? names.GetValueOrDefault(id.Value) : null;

            static string Day(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private async Task ThrowIfTakenAsync(int id, string tag, string serial, UserAndOrganizationDto userOrg)
        {
            if (await _assets.AnyAsync(asset => asset.OrganizationId == userOrg.OrganizationId && asset.Id != id && asset.AssetTag == tag))
            {
                throw new ValidationException(ErrorCodes.InventoryTagTaken, $"Asset tag {tag} is already used");
            }

            if (serial == null)
            {
                return;
            }

            var owner = await _assets
                .Where(asset => asset.OrganizationId == userOrg.OrganizationId && asset.Id != id && asset.Serial == serial)
                .Select(asset => asset.AssetTag)
                .FirstOrDefaultAsync();
            if (owner != null)
            {
                throw new ValidationException(ErrorCodes.InventorySerialTaken, $"Serial {serial} already belongs to {owner}");
            }
        }

        private async Task ThrowIfEntryMissingAsync(int? id, InventoryListKind kind, string label, UserAndOrganizationDto userOrg)
        {
            if (id.HasValue && !await _entries.AnyAsync(entry => entry.OrganizationId == userOrg.OrganizationId && entry.Id == id && entry.Kind == kind))
            {
                throw NotFound(label);
            }
        }

        private Task SaveAsync(InventoryAsset asset, UserAndOrganizationDto userOrg)
        {
            return InventoryRules.SaveAsync(_uow, userOrg.UserId, $"Asset tag {asset.AssetTag} or its serial is already used");
        }

        private static int Number(string id)
        {
            return int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        }

        private static ValidationException Invalid(string message)
        {
            return new ValidationException(ErrorCodes.InventoryInvalid, message);
        }

        private static ValidationException NotFound(string entity)
        {
            return new ValidationException(ErrorCodes.InventoryNotFound, $"{entity} not found");
        }
    }
}
