using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models.Inventory;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public class InventorySetupService : IInventorySetupService
    {
        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<InventoryListEntry> _entries;
        private readonly DbSet<InventoryStatus> _statuses;
        private readonly DbSet<InventoryField> _fields;
        private readonly DbSet<InventoryFieldset> _fieldsets;
        private readonly DbSet<InventoryFieldsetField> _fieldsetFields;
        private readonly DbSet<InventoryModel> _models;
        private readonly DbSet<InventoryAsset> _assets;
        private readonly DbSet<InventoryAssetValue> _values;

        public InventorySetupService(IUnitOfWork2 uow)
        {
            _uow = uow;
            _entries = uow.GetDbSet<InventoryListEntry>();
            _statuses = uow.GetDbSet<InventoryStatus>();
            _fields = uow.GetDbSet<InventoryField>();
            _fieldsets = uow.GetDbSet<InventoryFieldset>();
            _fieldsetFields = uow.GetDbSet<InventoryFieldsetField>();
            _models = uow.GetDbSet<InventoryModel>();
            _assets = uow.GetDbSet<InventoryAsset>();
            _values = uow.GetDbSet<InventoryAssetValue>();
        }

        public async Task<InventorySetupDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var organizationId = userOrg.OrganizationId;
            var assets = _assets.AsNoTracking().Where(asset => asset.OrganizationId == organizationId);

            var entries = await _entries
                .AsNoTracking()
                .Where(entry => entry.OrganizationId == organizationId)
                .Select(entry => new InventoryListEntryDto
                {
                    Id = entry.Id,
                    Kind = entry.Kind,
                    Name = entry.Name,
                    Details = entry.Details,
                    AssetCount = entry.Kind == InventoryListKind.Category ? assets.Count(asset => asset.Model.CategoryId == entry.Id)
                        : entry.Kind == InventoryListKind.Company ? assets.Count(asset => asset.CompanyId == entry.Id)
                        : entry.Kind == InventoryListKind.Manufacturer ? assets.Count(asset => asset.Model.ManufacturerId == entry.Id)
                        : entry.Kind == InventoryListKind.Supplier ? assets.Count(asset => asset.SupplierId == entry.Id)
                        : assets.Count(asset => asset.LocationId == entry.Id)
                })
                .ToListAsync(cancellationToken);

            var statuses = await _statuses
                .AsNoTracking()
                .Where(status => status.OrganizationId == organizationId)
                .Select(status => new InventoryStatusDto
                {
                    Id = status.Id,
                    Name = status.Name,
                    Type = status.Type,
                    AssetCount = assets.Count(asset => asset.StatusId == status.Id)
                })
                .ToListAsync(cancellationToken);

            var fields = await _fields
                .AsNoTracking()
                .Where(field => field.OrganizationId == organizationId)
                .ToListAsync(cancellationToken);

            var fieldsets = await _fieldsets
                .AsNoTracking()
                .Where(fieldset => fieldset.OrganizationId == organizationId)
                .Select(fieldset => new InventoryFieldsetDto
                {
                    Id = fieldset.Id,
                    Name = fieldset.Name,
                    FieldIds = fieldset.Fields.OrderBy(field => field.Position).Select(field => field.FieldId).ToList(),
                    ModelCount = _models.Count(model => model.FieldsetId == fieldset.Id)
                })
                .ToListAsync(cancellationToken);

            var models = await _models
                .AsNoTracking()
                .Where(model => model.OrganizationId == organizationId)
                .Select(model => new InventoryModelDto
                {
                    Id = model.Id,
                    Name = model.Name,
                    ModelNumber = model.ModelNumber,
                    CategoryId = model.CategoryId,
                    ManufacturerId = model.ManufacturerId,
                    FieldsetId = model.FieldsetId,
                    DepreciationMonths = model.DepreciationMonths,
                    AssetCount = assets.Count(asset => asset.ModelId == model.Id)
                })
                .ToListAsync(cancellationToken);

            return new InventorySetupDto
            {
                Entries = ByName(entries, entry => entry.Name),
                Statuses = statuses.OrderBy(status => status.Type).ThenBy(status => status.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
                Fields = ByName(fields, field => field.Name).Select(field => new InventoryFieldDto
                {
                    Id = field.Id,
                    Name = field.Name,
                    HelpText = field.HelpText,
                    Element = field.Element,
                    Options = InventoryRules.SplitLines(field.Options)
                }).ToList(),
                Fieldsets = ByName(fieldsets, fieldset => fieldset.Name),
                Models = ByName(models, model => model.Name)
            };
        }

        public async Task<int> SaveEntryAsync(InventoryListEntryDto input, UserAndOrganizationDto userOrg)
        {
            var name = InventoryRules.RequiredText(input.Name, InventoryListEntry.MaxNameLength, "Name");

            InventoryListEntry entry;
            if (input.Id.HasValue)
            {
                entry = await EntryAsync(input.Id.Value, userOrg);
            }
            else
            {
                if (!Enum.IsDefined(input.Kind))
                {
                    throw Invalid("Unknown list");
                }

                entry = new InventoryListEntry { OrganizationId = userOrg.OrganizationId, Kind = input.Kind };
                _entries.Add(entry);
            }

            entry.Name = name;
            entry.Details = Details(entry.Kind, input.Details);
            await SaveNamedAsync(name, userOrg);
            return entry.Id;
        }

        public async Task DeleteEntryAsync(int id, UserAndOrganizationDto userOrg)
        {
            var entry = await EntryAsync(id, userOrg);
            if (await _models.AnyAsync(model => model.CategoryId == id || model.ManufacturerId == id)
                || await _assets.AnyAsync(asset => asset.CompanyId == id
                                                   || asset.SupplierId == id
                                                   || asset.LocationId == id
                                                   || asset.DefaultLocationId == id
                                                   || asset.AssignedLocationId == id))
            {
                throw InUse(entry.Name);
            }

            entry.IsDeleted = true;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<int> SaveStatusAsync(InventoryStatusInputDto input, UserAndOrganizationDto userOrg)
        {
            var name = InventoryRules.RequiredText(input.Name, InventoryStatus.MaxNameLength, "Name");
            if (!Enum.IsDefined(input.Type))
            {
                throw Invalid("Status type is required");
            }

            InventoryStatus status;
            if (input.Id.HasValue)
            {
                status = await StatusAsync(input.Id.Value, userOrg);
                if (status.Type != input.Type)
                {
                    await ThrowIfLastOfTypeAsync(status);
                    if (status.Type == InventoryStatusType.Deployed
                        && await _assets.AnyAsync(asset => asset.StatusId == status.Id && asset.AssigneeType != null))
                    {
                        throw new ValidationException(ErrorCodes.InventoryInUse, $"Assets with the status \"{status.Name}\" are checked out, so its type can't change");
                    }
                }
            }
            else
            {
                status = new InventoryStatus { OrganizationId = userOrg.OrganizationId };
                _statuses.Add(status);
            }

            status.Name = name;
            status.Type = input.Type;
            await SaveNamedAsync(name, userOrg);
            return status.Id;
        }

        public async Task DeleteStatusAsync(int id, UserAndOrganizationDto userOrg)
        {
            var status = await StatusAsync(id, userOrg);
            if (await _assets.AnyAsync(asset => asset.StatusId == id))
            {
                throw InUse(status.Name);
            }

            await ThrowIfLastOfTypeAsync(status);
            status.IsDeleted = true;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<int> SaveFieldAsync(InventoryFieldDto input, UserAndOrganizationDto userOrg)
        {
            var name = InventoryRules.RequiredText(input.Name, InventoryField.MaxNameLength, "Name");
            var helpText = InventoryRules.OptionalText(input.HelpText, InventoryField.MaxHelpTextLength, "Help text");
            if (!Enum.IsDefined(input.Element))
            {
                throw Invalid("Field type is required");
            }

            var options = input.Element == InventoryFieldElement.Text ? null : InventoryRules.JoinLines(input.Options);

            InventoryField field;
            if (input.Id.HasValue)
            {
                field = await FieldAsync(input.Id.Value, userOrg);
                if (field.Element != input.Element && await _values.AnyAsync(value => value.FieldId == field.Id))
                {
                    throw new ValidationException(ErrorCodes.InventoryInUse, $"Assets already have a value for \"{field.Name}\", so its type can't change");
                }
            }
            else
            {
                field = new InventoryField { OrganizationId = userOrg.OrganizationId };
                _fields.Add(field);
            }

            field.Name = name;
            field.HelpText = helpText;
            field.Element = input.Element;
            field.Options = options;
            await SaveNamedAsync(name, userOrg);
            return field.Id;
        }

        public async Task DeleteFieldAsync(int id, UserAndOrganizationDto userOrg)
        {
            var field = await FieldAsync(id, userOrg);
            if (await _values.AnyAsync(value => value.FieldId == id))
            {
                throw InUse(field.Name);
            }

            _fieldsetFields.RemoveRange(await _fieldsetFields.Where(row => row.FieldId == id).ToListAsync());
            field.IsDeleted = true;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<int> SaveFieldsetAsync(InventoryFieldsetDto input, UserAndOrganizationDto userOrg)
        {
            var name = InventoryRules.RequiredText(input.Name, InventoryFieldset.MaxNameLength, "Name");
            var fieldIds = (input.FieldIds ?? new List<int>()).Distinct().ToList();
            if (await _fields.CountAsync(field => field.OrganizationId == userOrg.OrganizationId && fieldIds.Contains(field.Id)) != fieldIds.Count)
            {
                throw NotFound("Field");
            }

            InventoryFieldset fieldset;
            if (input.Id.HasValue)
            {
                fieldset = await FieldsetAsync(input.Id.Value, userOrg);
            }
            else
            {
                fieldset = new InventoryFieldset { OrganizationId = userOrg.OrganizationId };
                _fieldsets.Add(fieldset);
            }

            fieldset.Name = name;
            foreach (var removed in fieldset.Fields.Where(row => !fieldIds.Contains(row.FieldId)).ToList())
            {
                fieldset.Fields.Remove(removed);
            }

            for (var position = 0; position < fieldIds.Count; position++)
            {
                var row = fieldset.Fields.FirstOrDefault(existing => existing.FieldId == fieldIds[position]);
                if (row == null)
                {
                    row = new InventoryFieldsetField { FieldId = fieldIds[position] };
                    fieldset.Fields.Add(row);
                }

                row.Position = position;
            }

            await SaveNamedAsync(name, userOrg);
            return fieldset.Id;
        }

        public async Task DeleteFieldsetAsync(int id, UserAndOrganizationDto userOrg)
        {
            var fieldset = await FieldsetAsync(id, userOrg);
            if (await _models.AnyAsync(model => model.FieldsetId == id))
            {
                throw InUse(fieldset.Name);
            }

            fieldset.IsDeleted = true;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<int> SaveModelAsync(InventoryModelDto input, UserAndOrganizationDto userOrg)
        {
            var name = InventoryRules.RequiredText(input.Name, InventoryModel.MaxNameLength, "Name");
            var modelNumber = InventoryRules.OptionalText(input.ModelNumber, InventoryModel.MaxModelNumberLength, "Model number");
            if (input.CategoryId == null)
            {
                throw Invalid("Category is required");
            }

            await ThrowIfEntryMissingAsync(input.CategoryId, InventoryListKind.Category, userOrg);
            await ThrowIfEntryMissingAsync(input.ManufacturerId, InventoryListKind.Manufacturer, userOrg);
            if (input.FieldsetId.HasValue)
            {
                await FieldsetAsync(input.FieldsetId.Value, userOrg);
            }

            if (input.DepreciationMonths is < 0 or > InventoryAsset.MaxMonths)
            {
                throw Invalid($"Depreciation must be between 0 and {InventoryAsset.MaxMonths} months");
            }

            InventoryModel model;
            if (input.Id.HasValue)
            {
                model = await ModelAsync(input.Id.Value, userOrg);
            }
            else
            {
                model = new InventoryModel { OrganizationId = userOrg.OrganizationId };
                _models.Add(model);
            }

            model.Name = name;
            model.ModelNumber = modelNumber;
            model.CategoryId = input.CategoryId;
            model.ManufacturerId = input.ManufacturerId;
            model.FieldsetId = input.FieldsetId;
            model.DepreciationMonths = input.DepreciationMonths > 0 ? input.DepreciationMonths : null;
            await SaveNamedAsync(name, userOrg);
            return model.Id;
        }

        public async Task DeleteModelAsync(int id, UserAndOrganizationDto userOrg)
        {
            var model = await ModelAsync(id, userOrg);
            if (await _assets.AnyAsync(asset => asset.ModelId == id))
            {
                throw InUse(model.Name);
            }

            model.IsDeleted = true;
            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        private static string Details(InventoryListKind kind, string value)
        {
            if (kind is not (InventoryListKind.Location or InventoryListKind.Manufacturer))
            {
                return null;
            }

            var isManufacturer = kind == InventoryListKind.Manufacturer;
            var details = InventoryRules.OptionalText(value, InventoryListEntry.MaxDetailsLength, isManufacturer ? "Support page" : "Address");
            if (isManufacturer
                && details != null
                && !(Uri.TryCreate(details, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)))
            {
                throw Invalid("Support page must be a web address that starts with https://");
            }

            return details;
        }

        private static List<T> ByName<T>(IEnumerable<T> rows, Func<T, string> name)
        {
            return rows.OrderBy(name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private async Task ThrowIfLastOfTypeAsync(InventoryStatus status)
        {
            if (status.Type is InventoryStatusType.Deployed or InventoryStatusType.Ready
                && !await _statuses.AnyAsync(other => other.OrganizationId == status.OrganizationId && other.Type == status.Type && other.Id != status.Id))
            {
                throw new ValidationException(ErrorCodes.InventoryInUse, $"\"{status.Name}\" is the only status of its type, and check-out and check-in need one");
            }
        }

        private async Task ThrowIfEntryMissingAsync(int? id, InventoryListKind kind, UserAndOrganizationDto userOrg)
        {
            if (id.HasValue && !await _entries.AnyAsync(entry => entry.OrganizationId == userOrg.OrganizationId && entry.Id == id && entry.Kind == kind))
            {
                throw NotFound(kind.ToString());
            }
        }

        private async Task<InventoryListEntry> EntryAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _entries.FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id) ?? throw NotFound("Entry");
        }

        private async Task<InventoryStatus> StatusAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _statuses.FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id) ?? throw NotFound("Status");
        }

        private async Task<InventoryField> FieldAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _fields.FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id) ?? throw NotFound("Field");
        }

        private async Task<InventoryFieldset> FieldsetAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _fieldsets
                .Include(row => row.Fields)
                .FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id) ?? throw NotFound("Fieldset");
        }

        private async Task<InventoryModel> ModelAsync(int id, UserAndOrganizationDto userOrg)
        {
            return await _models.FirstOrDefaultAsync(row => row.OrganizationId == userOrg.OrganizationId && row.Id == id) ?? throw NotFound("Model");
        }

        private Task SaveNamedAsync(string name, UserAndOrganizationDto userOrg)
        {
            return InventoryRules.SaveAsync(_uow, userOrg.UserId, $"\"{name}\" already exists");
        }

        private static ValidationException Invalid(string message)
        {
            return new ValidationException(ErrorCodes.InventoryInvalid, message);
        }

        private static ValidationException InUse(string name)
        {
            return new ValidationException(ErrorCodes.InventoryInUse, $"\"{name}\" is still in use");
        }

        private static ValidationException NotFound(string entity)
        {
            return new ValidationException(ErrorCodes.InventoryNotFound, $"{entity} not found");
        }
    }
}
