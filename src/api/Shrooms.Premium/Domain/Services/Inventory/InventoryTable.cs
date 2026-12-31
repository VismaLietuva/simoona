using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    /// <summary>A CSV or Excel file read by column name, so the order of the columns does not matter.</summary>
    public class InventoryTable
    {
        private const int WindowsBaltic = 1257;

        private static readonly Regex LeadingDate = new Regex(@"^\d{4}-\d{2}-\d{2}(?=\s|$)", RegexOptions.Compiled);

        private static readonly string[] DateFormats = { "yyyy-MM-dd", "yyyy/M/d", "yyyy.M.d", "M/d/yyyy", "M/d/yy", "d.M.yyyy" };

        private static readonly string[] MomentFormats = { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm" };

        private readonly Dictionary<string, int> _columns = new Dictionary<string, int>();
        private readonly HashSet<int> _read = new HashSet<int>();

        private InventoryTable(IReadOnlyList<string> headers, IReadOnlyList<InventoryTableRow> rows)
        {
            Headers = headers;
            Rows = rows;
            for (var i = 0; i < headers.Count; i++)
            {
                _columns.TryAdd(Key(headers[i]), i);
            }

            // Snipe-IT's report can have two columns named Notes: the holder's come first, the asset's last.
            var notes = headers.ToList().FindLastIndex(header => Key(header) == "notes");
            if (notes >= 0)
            {
                _columns["notes"] = notes;
            }
        }

        public IReadOnlyList<string> Headers { get; }

        public IReadOnlyList<InventoryTableRow> Rows { get; }

        public IEnumerable<string> UnreadHeaders => Headers.Where((header, index) => header.Length > 0 && !_read.Contains(index));

        public static InventoryTable Read(Stream stream, string fileName)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var reader = Path.GetExtension(fileName).ToLowerInvariant() is ".xlsx" or ".xls"
                ? ExcelReaderFactory.CreateReader(stream)
                : ExcelReaderFactory.CreateCsvReader(stream, new ExcelReaderConfiguration
                {
                    FallbackEncoding = Encoding.GetEncoding(WindowsBaltic),
                    AutodetectSeparators = new[] { ',', ';', '\t' }
                });

            List<string> headers = null;
            var rows = new List<InventoryTableRow>();
            for (var number = 1; reader.Read(); number++)
            {
                var cells = Enumerable.Range(0, reader.FieldCount).Select(index => Text(reader.GetValue(index))).ToList();
                if (cells.All(cell => cell.Length == 0))
                {
                    continue;
                }

                if (headers == null)
                {
                    headers = cells;
                }
                else
                {
                    rows.Add(new InventoryTableRow(number, cells));
                }
            }

            return new InventoryTable(headers ?? new List<string>(), rows);
        }

        public static string Key(string header)
        {
            return new string((header ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        public static bool TryDate(string text, out DateOnly date)
        {
            var match = LeadingDate.Match(text);
            return DateOnly.TryParseExact(match.Success ? match.Value : text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        /// <summary>A date with the time of day after it; midnight when there is none.</summary>
        public static bool TryMoment(string text, out DateTime moment)
        {
            var isRead = DateTime.TryParseExact(text, MomentFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out moment);
            if (!isRead && TryDate(text, out var date))
            {
                moment = date.ToDateTime(TimeOnly.MinValue);
                isRead = true;
            }

            return isRead;
        }

        /// <summary>Reads 1,070.00, 1.070,00 and 1070,00 alike. A single comma before three digits separates thousands.</summary>
        public static bool TryMoney(string text, out decimal amount)
        {
            var digits = new string(text.Where(c => char.IsAsciiDigit(c) || c is ',' or '.' or '-').ToArray());
            var last = digits.LastIndexOfAny(new[] { ',', '.' });
            if (last >= 0)
            {
                var separator = digits[last];
                var isGrouping = digits.IndexOf(separator) != last
                                 || (separator == ',' && !digits.Contains('.') && digits.Length - last - 1 == 3);
                var whole = digits[..last].Replace(",", string.Empty).Replace(".", string.Empty);
                digits = isGrouping ? whole + digits[(last + 1)..] : $"{whole}.{digits[(last + 1)..]}";
            }

            return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
        }

        public bool Has(params string[] keys)
        {
            return keys.Any(_columns.ContainsKey);
        }

        /// <summary>The first of the named columns that has a value in the row, or null.</summary>
        public string Get(InventoryTableRow row, params string[] keys)
        {
            string found = null;
            foreach (var key in keys)
            {
                if (_columns.TryGetValue(key, out var index))
                {
                    _read.Add(index);
                    found ??= index < row.Cells.Count && row.Cells[index].Length > 0 ? row.Cells[index] : null;
                }
            }

            return found;
        }

        private static string Text(object value)
        {
            return value switch
            {
                null => string.Empty,
                DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString().Trim()
            };
        }
    }
}
