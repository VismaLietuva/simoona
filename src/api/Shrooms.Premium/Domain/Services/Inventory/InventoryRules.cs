using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Exceptions;
using Shrooms.Premium.Domain.Services.Vacations;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public static class InventoryRules
    {
        public const int WarrantyNoticeDays = 90;

        private static readonly Regex NumberedTag = new Regex(@"^(.*?)(\d{1,15})$", RegexOptions.Compiled);

        public static bool SameName(string a, string b)
        {
            return string.Compare(a?.Trim(), b?.Trim(), CultureInfo.InvariantCulture, CompareOptions.IgnoreCase) == 0;
        }

        public static string RequiredText(string value, int maxLength, string label)
        {
            return OptionalText(value, maxLength, label)
                   ?? throw new ValidationException(ErrorCodes.InventoryInvalid, $"{label} is required");
        }

        public static string OptionalText(string value, int maxLength, string label)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            return text.Length <= maxLength
                ? text
                : throw new ValidationException(ErrorCodes.InventoryInvalid, $"{label} can't be longer than {maxLength} characters");
        }

        public static IList<string> SplitLines(string value)
        {
            return (value ?? string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string JoinLines(IEnumerable<string> values)
        {
            var lines = SplitLines(string.Join('\n', values ?? Enumerable.Empty<string>()));
            return lines.Count == 0 ? null : string.Join('\n', lines);
        }

        public static DateTime ToUtc(DateTime local)
        {
            return VacationCalculator.ToUtcFrom(local, DataLayerConstants.DefaultTimeZone);
        }

        public static DateOnly LocalDay(DateTime utc)
        {
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.SpecifyKind(utc, DateTimeKind.Utc), DataLayerConstants.DefaultTimeZone));
        }

        public static DateOnly? WarrantyExpires(DateOnly? purchased, int? months)
        {
            return purchased.HasValue && months > 0 ? purchased.Value.AddMonths(months.Value) : null;
        }

        /// <summary>Straight-line depreciation by whole months since the purchase.</summary>
        public static double? CurrentValue(decimal? cost, DateOnly? purchased, int? months, DateOnly today)
        {
            if (cost == null || purchased == null || !(months > 0))
            {
                return null;
            }

            var elapsed = ((today.Year - purchased.Value.Year) * 12) + today.Month - purchased.Value.Month;
            if (purchased.Value.AddMonths(Math.Max(elapsed, 0)) > today)
            {
                elapsed--;
            }

            var left = months.Value - Math.Clamp(elapsed, 0, months.Value);
            return (double)Math.Round(cost.Value * left / months.Value, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>The next free number after the highest one of the most used prefix: AB0041 gives AB0042.</summary>
        public static string NextTag(IEnumerable<string> tags)
        {
            var series = tags
                .Select(tag => NumberedTag.Match(tag ?? string.Empty))
                .Where(match => match.Success)
                .Select(match => (Prefix: match.Groups[1].Value, Digits: match.Groups[2].Value, Number: long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)))
                .GroupBy(tag => tag.Prefix, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .FirstOrDefault();
            if (series == null)
            {
                return null;
            }

            var last = series.MaxBy(tag => tag.Number);
            return last.Prefix + (last.Number + 1).ToString(CultureInfo.InvariantCulture).PadLeft(last.Digits.Length, '0');
        }

        public static async Task SaveAsync(IUnitOfWork2 uow, string userId, string duplicateMessage)
        {
            try
            {
                await uow.SaveChangesAsync(userId);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ValidationException(ErrorCodes.InventoryChanged, "Someone else has just changed this asset. Reload the page and try again");
            }
            catch (DbUpdateException e) when (e.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
            {
                throw new ValidationException(ErrorCodes.InventoryDuplicate, duplicateMessage);
            }
        }
    }
}
