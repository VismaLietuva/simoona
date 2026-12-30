using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    /// <summary>Everything an import looks up by name, loaded once and kept up to date with what the import adds.</summary>
    public class InventoryCatalog
    {
        private readonly int _organizationId;
        private readonly DbSet<InventoryListEntry> _entrySet;
        private readonly DbSet<InventoryStatus> _statusSet;
        private readonly DbSet<InventoryField> _fieldSet;
        private readonly DbSet<InventoryFieldset> _fieldsetSet;
        private readonly DbSet<InventoryModel> _modelSet;

        private Dictionary<(InventoryListKind Kind, string Name), InventoryListEntry> _entries;

        private InventoryCatalog(IUnitOfWork2 uow, int organizationId)
        {
            _organizationId = organizationId;
            _entrySet = uow.GetDbSet<InventoryListEntry>();
            _statusSet = uow.GetDbSet<InventoryStatus>();
            _fieldSet = uow.GetDbSet<InventoryField>();
            _fieldsetSet = uow.GetDbSet<InventoryFieldset>();
            _modelSet = uow.GetDbSet<InventoryModel>();
        }

        public Dictionary<string, InventoryStatus> Statuses { get; private set; }

        public Dictionary<string, InventoryField> Fields { get; private set; }

        public Dictionary<string, InventoryFieldset> Fieldsets { get; private set; }

        public Dictionary<string, InventoryModel> Models { get; private set; }

        public static async Task<InventoryCatalog> LoadAsync(IUnitOfWork2 uow, int organizationId)
        {
            var catalog = new InventoryCatalog(uow, organizationId);
            catalog._entries = await catalog._entrySet
                .Where(row => row.OrganizationId == organizationId)
                .ToDictionaryAsync(row => (row.Kind, Key(row.Name)));
            catalog.Statuses = await catalog._statusSet
                .Where(row => row.OrganizationId == organizationId)
                .ToDictionaryAsync(row => row.Name, StringComparer.OrdinalIgnoreCase);
            catalog.Fields = await catalog._fieldSet
                .Where(row => row.OrganizationId == organizationId)
                .ToDictionaryAsync(row => row.Name, StringComparer.OrdinalIgnoreCase);
            catalog.Fieldsets = await catalog._fieldsetSet
                .Include(row => row.Fields)
                .Where(row => row.OrganizationId == organizationId)
                .ToDictionaryAsync(row => row.Name, StringComparer.OrdinalIgnoreCase);
            catalog.Models = await catalog._modelSet
                .Include(row => row.Category)
                .Include(row => row.Fieldset)
                .Where(row => row.OrganizationId == organizationId)
                .ToDictionaryAsync(row => row.Name, StringComparer.OrdinalIgnoreCase);
            return catalog;
        }

        public (InventoryListEntry Entry, bool IsNew) Entry(InventoryListKind kind, string name)
        {
            if (_entries.TryGetValue((kind, Key(name)), out var entry))
            {
                return (entry, false);
            }

            entry = new InventoryListEntry { OrganizationId = _organizationId, Kind = kind, Name = name };
            _entrySet.Add(entry);
            _entries.Add((kind, Key(name)), entry);
            return (entry, true);
        }

        public InventoryListEntry FindEntry(InventoryListKind kind, string name)
        {
            return _entries.GetValueOrDefault((kind, Key(name)));
        }

        public string EntryName(int? id)
        {
            return id.HasValue ? _entries.Values.FirstOrDefault(entry => entry.Id == id)?.Name : null;
        }

        public (InventoryStatus Status, bool IsNew) Status(string name)
        {
            // Snipe-IT's list writes the status type after the name: "Broken Undeployable".
            var known = Statuses.GetValueOrDefault(name)
                        ?? Statuses.Values
                            .Where(status => name.StartsWith(status.Name + " ", StringComparison.OrdinalIgnoreCase))
                            .MaxBy(status => status.Name.Length);
            if (known != null)
            {
                return (known, false);
            }

            var created = new InventoryStatus { OrganizationId = _organizationId, Name = name, Type = InventoryStatusType.Pending };
            _statusSet.Add(created);
            Statuses.Add(name, created);
            return (created, true);
        }

        public InventoryField AddField(string name)
        {
            var field = new InventoryField { OrganizationId = _organizationId, Name = name };
            _fieldSet.Add(field);
            Fields.Add(name, field);
            return field;
        }

        public InventoryFieldset AddFieldset(string name)
        {
            var fieldset = new InventoryFieldset { OrganizationId = _organizationId, Name = name };
            _fieldsetSet.Add(fieldset);
            Fieldsets.Add(name, fieldset);
            return fieldset;
        }

        public InventoryModel AddModel(string name)
        {
            var model = new InventoryModel { OrganizationId = _organizationId, Name = name };
            _modelSet.Add(model);
            Models.Add(name, model);
            return model;
        }

        /// <summary>
        /// The field export joins fieldset names with single spaces ("Disk Computer Fieldset"),
        /// so the text is taken apart with the names that exist. Null when it does not add up.
        /// </summary>
        public IList<InventoryFieldset> SplitFieldsets(string text)
        {
            var rest = text.Trim();
            if (rest.Length == 0)
            {
                return new List<InventoryFieldset>();
            }

            foreach (var fieldset in Fieldsets.Values
                         .Where(row => rest.StartsWith(row.Name, StringComparison.OrdinalIgnoreCase)
                                       && (rest.Length == row.Name.Length || char.IsWhiteSpace(rest[row.Name.Length])))
                         .OrderByDescending(row => row.Name.Length))
            {
                var others = SplitFieldsets(rest[fieldset.Name.Length..]);
                if (others != null)
                {
                    others.Insert(0, fieldset);
                    return others;
                }
            }

            return null;
        }

        private static string Key(string name)
        {
            return name.Trim().ToUpperInvariant();
        }
    }
}
