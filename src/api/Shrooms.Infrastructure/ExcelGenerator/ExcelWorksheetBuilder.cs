using OfficeOpenXml;
using OfficeOpenXml.Style;
using OfficeOpenXml.Table;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure.ExcelGenerator;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace Shrooms.Infrastructure.ExcelGenerator
{
    public class ExcelWorksheetBuilder : IExcelWorksheetBuilder
    {
        private readonly ExcelWorksheet _worksheet;
        private readonly IExcelRowCollection _excelRowCollection;

        private readonly bool _isHeaderPresent;

        public ExcelWorksheetBuilder(
            ExcelWorksheet worksheet,
            bool isHeaderPresent = false,
            IExcelRowCollection excelRowCollection = null)
        {
            _worksheet = worksheet;
            _isHeaderPresent = isHeaderPresent;
            _excelRowCollection = excelRowCollection;
        }

        public IExcelWorksheetBuilder AddHeader(params string[] headerParts)
        {
            return AddHeader(headerParts.AsEnumerable());
        }

        public IExcelWorksheetBuilder AddHeader(IEnumerable<string> headerParts)
        {
            var index = 1;

            foreach (var item in headerParts)
            {
                _worksheet.Cells[1, index].Value = item;
                index++;
            }

            _worksheet.Cells[1, 1, 1, index - 1].AutoFilter = true;
            _worksheet.Cells[1, 1, 1, index - 1].Style.Font.Bold = true;

            return new ExcelWorksheetBuilder(_worksheet, true, _excelRowCollection);
        }

        public IExcelWorksheetBuilder AsTableWithTotals(string tableName, string totalsLabel, params string[] summedColumns)
        {
            var dimension = _worksheet.Dimension;

            if (dimension == null)
            {
                throw new InvalidOperationException($"{nameof(AddHeader)} or {nameof(AddRows)} has to be called before {nameof(AsTableWithTotals)}");
            }

            var range = _worksheet.Cells[dimension.Start.Row, dimension.Start.Column, dimension.End.Row, dimension.End.Column];

            range.AutoFilter = false;

            var table = _worksheet.Tables.Add(range, tableName);
            table.TableStyle = TableStyles.None;
            table.ShowTotal = true;
            table.Columns[0].TotalsRowLabel = totalsLabel;

            foreach (var column in summedColumns)
            {
                var tableColumn = table.Columns[column] ?? throw new ArgumentException($"Table '{tableName}' has no column named '{column}'.", nameof(summedColumns));
                tableColumn.TotalsRowFunction = RowFunctions.Sum;
            }

            var totalsRow = _worksheet.Cells[table.Address.End.Row, table.Address.Start.Column, table.Address.End.Row, table.Address.End.Column];
            totalsRow.Style.Font.Bold = true;
            totalsRow.Calculate();

            var tableBorder = _worksheet.Cells[table.Address.Address].Style.Border;
            tableBorder.Top.Style = ExcelBorderStyle.Thin;
            tableBorder.Bottom.Style = ExcelBorderStyle.Thin;
            tableBorder.Left.Style = ExcelBorderStyle.Thin;
            tableBorder.Right.Style = ExcelBorderStyle.Thin;

            return this;
        }

        public IExcelWorksheetBuilder AutoFitColumns(int minimumWidth, int maximumWidth)
        {
            _worksheet.Cells.AutoFitColumns(minimumWidth, maximumWidth);

            return this;
        }

        public IExcelWorksheetBuilder AutoFitColumns()
        {
            return AutoFitColumns(ExcelWorksheetBuilderConstants.MinimmumColumnWidth, ExcelWorksheetBuilderConstants.MaximumColumnWidth);
        }

        public IExcelWorksheetBuilder AddRows<T>(IQueryable<T> data, Expression<Func<T, IExcelRow>> expression, bool applyAutoFit = true)
        {
            return AddRows(new ExcelRowCollection(data.Select(expression).ToList()), applyAutoFit);
        }

        public IExcelWorksheetBuilder AddRows(IExcelRowCollection rowCollection, bool applyAutoFit = true)
        {
            foreach (var internalCell in rowCollection)
            {
                AddColumnContent(internalCell);
            }

            if (applyAutoFit)
            {
                AutoFitColumns();
            }

            return new ExcelWorksheetBuilder(_worksheet, _isHeaderPresent, rowCollection);
        }

        public IExcelWorksheetBuilder AddColumnsPadding(params double[] paddings)
        {
            var columnIndex = 1;

            foreach (var padding in paddings)
            {
                _worksheet.Column(columnIndex++).Width += padding;
            }

            return this;
        }

        public IExcelWorksheetBuilder AddColumnSequence<T>(IEnumerable<T> data, Func<T, IExcelColumn> mapFuction, int moveToNextRowAfter, bool applyAutoFit = true)
        {
            var excelRowCollection = new ExcelRowCollection();
            var excelRow = new ExcelRow();
            var columnIndex = 0;

            foreach (var column in data)
            {
                if (columnIndex % moveToNextRowAfter == 0 && columnIndex != 0)
                {
                    excelRowCollection.Add(excelRow);
                    excelRow = new ExcelRow();
                }

                excelRow.Add(mapFuction(column));
                columnIndex++;
            }

            if (excelRow.Any())
            {
                excelRowCollection.Add(excelRow);
            }

            return AddRows(excelRowCollection, applyAutoFit);
        }

        public IExcelWorksheetBuilder AddRowPadding(double padding)
        {
            if (_excelRowCollection == null)
            {
                throw new InvalidOperationException($"{nameof(AddRows)} or {nameof(AddColumnSequence)} has to be called");
            }

            var rowIndex = 1;

            foreach (var unused in _excelRowCollection.Rows)
            {
                _worksheet.Row(rowIndex++).Height += padding;
            }

            return this;
        }

        public IExcelWorksheetBuilder AddColumnsPadding(double padding)
        {
            if (_excelRowCollection == null)
            {
                throw new InvalidOperationException($"{nameof(AddRows)} or {nameof(AddColumnSequence)} has to be called");
            }

            if (!_excelRowCollection.Rows.Any())
            {
                return this;
            }

            var maxColumnCount = _excelRowCollection.Rows
                .Max(row => row.Count());

            return AddColumnPadding(padding, maxColumnCount);
        }

        public IExcelWorksheetBuilder AddColumnPadding(double padding, int columnCount)
        {
            for (var i = 1; i <= columnCount; i++)
            {
                _worksheet.Column(i).Width += padding;
            }

            return this;
        }

        private void AddColumnContent(IExcelColumnInternal internalColumn)
        {
            var columnRange = GetColumnRange(internalColumn);
            var columnStyle = columnRange.Style;

            if (internalColumn.Column.Formula == null)
            {
                columnRange.Value = internalColumn.Column.Value ?? string.Empty;
            }
            else
            {
                columnRange.Formula = internalColumn.Column.Formula;
                columnRange.Calculate();
            }

            columnRange.Style.Numberformat.Format = internalColumn.Column.Format ?? columnRange.Style.Numberformat.Format;
            columnRange.Style.Font.Bold = internalColumn.Column.SetBoldFont;
            columnRange.Style.VerticalAlignment = internalColumn.Column.SetHorizontalTextCenter ? ExcelVerticalAlignment.Center : columnRange.Style.VerticalAlignment;
            columnRange.Style.HorizontalAlignment = internalColumn.Column.SetHorizontalTextCenter ? ExcelHorizontalAlignment.Center : columnRange.Style.HorizontalAlignment;

            columnStyle.WrapText = internalColumn.Column.WrapText;

            if (internalColumn.Column.Value is string stringValue && stringValue.Length > ExcelWorksheetBuilderConstants.MaximumTextCharacterLength)
            {
                columnStyle.WrapText = true;
            }

            ApplyBorderStyles(columnRange, internalColumn);
        }

        private void ApplyBorderStyles(ExcelRange columnRange, IExcelColumnInternal internalColumn)
        {
            columnRange.Style.Border.Top.Style = GetBorderStyle(internalColumn.Column.BorderTop);
            columnRange.Style.Border.Bottom.Style = GetBorderStyle(internalColumn.Column.BorderBottom);
            columnRange.Style.Border.Left.Style = GetBorderStyle(internalColumn.Column.BorderLeft);
            columnRange.Style.Border.Right.Style = GetBorderStyle(internalColumn.Column.BorderRight);
        }

        private ExcelBorderStyle GetBorderStyle(ExcelBorderStylePicker excelBorder)
        {
            return excelBorder switch
            {
                ExcelBorderStylePicker.None => ExcelBorderStyle.None,
                ExcelBorderStylePicker.Thin => ExcelBorderStyle.Thin,
                _ => ExcelBorderStyle.None
            };
        }

        private ExcelRange GetColumnRange(IExcelColumnInternal internalColumn)
        {
            if (!_isHeaderPresent)
            {
                return _worksheet.Cells[internalColumn.RowIndex, internalColumn.ColumnIndex];
            }

            return _worksheet.Cells[internalColumn.RowIndex + 1, internalColumn.ColumnIndex];
        }
    }
}
