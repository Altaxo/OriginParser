#region Copyright

/////////////////////////////////////////////////////////////////////////////
//    Altaxo:  a data processing and data plotting program
//    Copyright (C) 2002-2026 Dr. Dirk Lellinger
//
//    This program is free software; you can redistribute it and/or modify
//    it under the terms of the GNU General Public License as published by
//    the Free Software Foundation; either version 2 of the License, or
//    (at your option) any later version.
//
//    This program is distributed in the hope that it will be useful,
//    but WITHOUT ANY WARRANTY; without even the implied warranty of
//    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//    GNU General Public License for more details.
//
//    You should have received a copy of the GNU General Public License
//    along with this program; if not, write to the Free Software
//    Foundation, Inc., 675 Mass Ave, Cambridge, MA 02139, USA.
//
/////////////////////////////////////////////////////////////////////////////

#endregion Copyright

using System;
using System.IO;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Tests the described worksheet properties in the formula variations.</summary>
  public class TestVariationsOfColumnFormula
  {
    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju", new double[] { 1, 2, 3, 4, 5, 6, 7 }, new double[] { 7, 6, 5, 4, 3, 2, 1 })]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInA.opju", new double[] { 147, 72, 25, 0, -9, -8, -3 }, new double[] { 7, 6, 5, 4, 3, 2, 1 })]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInB.opju", new double[] { 1, 2, 3, 4, 5, 6, 7 }, new double[] { -29.5, -14, 1.5, 17, 32.5, 48, 63.5 })]
    public void ExpectContentAndMetadata(string shortFileName, double[] expectedA, double[] expectedB)
    {
      var parser = TwoColumnVariationAssertions.Parse("ColumnFormula", shortFileName);
      TwoColumnVariationAssertions.ExpectWorksheet(parser, expectedA, expectedB);
    }

    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju", null, null)]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInA.opju", "B*B*(B-4)", null)]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInB.opju", null, "(A-3)*15+A/2")]
    public void ExpectFormulaCommands(string shortFileName, string? expectedA, string? expectedB)
    {
      var parser = TwoColumnVariationAssertions.Parse("ColumnFormula", shortFileName);
      var columns = Assert.Single(Assert.Single(parser.Books).Sheets).Columns;
      Assert.Equal(expectedA, columns[0].Command);
      Assert.Equal(expectedB, columns[1].Command);
      Assert.Equal(expectedA, columns[0].Formula);
      Assert.Equal(expectedB, columns[1].Formula);
    }

    [Fact]
    public void FormulaReflectsExistingCommandMember()
    {
      var parser = TwoColumnVariationAssertions.Parse("ColumnFormula", "OneBookOneSheetTwoColumns_FormulaInA.opju");
      var column = Assert.Single(Assert.Single(parser.Books).Sheets).Columns[0];
      column.Command = "updated";
      Assert.Equal("updated", column.Formula);
    }

    [Theory]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInA.opju", 0, "B*B*(B-4)")]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInB.opju", 1, "(A-3)*15+A/2")]
    public void FormulaWithAlternatePageHeaderIsRead(string file, int columnIndex, string expected)
    {
      var data = CreateAlternateFormulaHeader(file);
      var parser = new OriginOpjuParser(new MemoryStream(data));
      var columns = Assert.Single(Assert.Single(parser.Books).Sheets).Columns;
      Assert.Equal(expected, columns[columnIndex].Formula);
      Assert.Null(columns[1 - columnIndex].Formula);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormulaWithoutDesignationMarkerIsRead(bool alternateHeader)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "ColumnFormula", "OneBookOneSheetTwoColumns_FormulaInA.opju");
      var data = alternateHeader ? CreateAlternateFormulaHeader("OneBookOneSheetTwoColumns_FormulaInA.opju") : File.ReadAllBytes(path);
      int marker = data.AsSpan().IndexOf(new byte[] { 0x82, 0x02, 0x08, 0x01, 0x99 });
      Assert.True(marker >= 0);
      data[marker + 3] = 0;
      int expression = data.AsSpan().IndexOf("B*B*(B-4)"u8);
      Assert.True(expression > 2);
      Assert.Equal(9, data[expression - 1]);
      data[expression - 2] = 5;
      data[expression - 1] = 3;
      "120"u8.CopyTo(data.AsSpan(expression));
      // Move the existing record terminator, leaving subsequent file offsets unchanged.
      Array.Copy(data, expression + 9, data, expression + 3, 6);
      Array.Clear(data, expression + 9, 6);

      var parser = new OriginOpjuParser(new MemoryStream(data));
      var columns = Assert.Single(Assert.Single(parser.Books).Sheets).Columns;
      Assert.Equal("120", columns[0].Formula);
      Assert.Null(columns[1].Formula);
      Assert.Equal(147, columns[0].Data[0].AsDouble());
    }

    [Fact]
    public void MalformedFormulaWithoutDesignationMarkerIsRejected()
    {
      var data = CreateAlternateFormulaHeader("OneBookOneSheetTwoColumns_FormulaInA.opju");
      int marker = data.AsSpan().IndexOf(new byte[] { 0x82, 0x02, 0x08, 0x01, 0x99 });
      int expression = data.AsSpan().IndexOf("B*B*(B-4)"u8);
      Assert.True(marker >= 0 && expression > 0);
      data[marker + 3] = 0;
      data[expression + 14] = 0;
      var error = Assert.Throws<InvalidDataException>(() => new OriginOpjuParser(new MemoryStream(data)));
      Assert.Contains("not terminated", error.Message);
    }

    [Fact]
    public void AlternatePageHeaderDoesNotHideMalformedFormula()
    {
      var data = CreateAlternateFormulaHeader("OneBookOneSheetTwoColumns_FormulaInA.opju");
      var expression = System.Text.Encoding.UTF8.GetBytes("B*B*(B-4)");
      int offset = data.AsSpan().IndexOf(expression);
      Assert.True(offset >= 0);
      data[offset + expression.Length + 5] = 0;
      var error = Assert.Throws<InvalidDataException>(() => new OriginOpjuParser(new MemoryStream(data)));
      Assert.Contains("not terminated", error.Message);
    }

    static byte[] CreateAlternateFormulaHeader(string file)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "ColumnFormula", file);
      var data = File.ReadAllBytes(path);
      byte[] oldHeader = { 0x80, 0x2A, 0x03, 0x00, 0x00, 0x06, 0x8D, 0x11, 0x85, 0xEB, 0x51, 0xB8, 0x1E, 0x85, 0xBB, 0xBF, 0x92, 0x24, 0x49, 0x92, 0x24, 0x49, 0xC2, 0xBF, 0x14 };
      byte[] newHeader = { 0x80, 0x26, 0x03, 0x00, 0x00, 0x06, 0x8D, 0xC3, 0x48, 0x0B, 0xB8, 0xBF, 0x92, 0x24, 0x49, 0x92, 0x24, 0x49, 0xC2, 0xBF, 0x14 };
      int start = data.AsSpan().IndexOf(oldHeader);
      Assert.True(start >= 0);
      int formulaStart = start + oldHeader.Length + 12 + 3 + 5;
      Assert.Equal(0x80, data[formulaStart]);
      int recordEnd = formulaStart + 2 + data[formulaStart + 1] + 5;
      Assert.Equal(0x0A, data[recordEnd - 1]);
      // Keep all following offsets unchanged when shortening the observed header.
      Array.Copy(data, start + oldHeader.Length, data, start + newHeader.Length, recordEnd - start - oldHeader.Length);
      Array.Copy(newHeader, 0, data, start, newHeader.Length);
      Array.Clear(data, recordEnd - 4, 4);
      return data;
    }

    [Theory(Skip = "Worksheet display row capacity is not decoded yet.")]
    [InlineData("OneBookOneSheetTwoColumns.opju")]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInA.opju")]
    [InlineData("OneBookOneSheetTwoColumns_FormulaInB.opju")]
    public void ExpectWorksheetRowCapacity(string shortFileName)
    {
      var parser = TwoColumnVariationAssertions.Parse("ColumnFormula", shortFileName);
      Assert.Equal(39, Assert.Single(Assert.Single(parser.Books).Sheets).RowCount);
    }
  }

  /// <summary>Common assertions for the formula and sparkline fixtures derived from the same worksheet.</summary>
  internal static class TwoColumnVariationAssertions
  {
    internal static OriginOpjuParser Parse(string folder, string shortFileName)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", folder, shortFileName);
      using var stream = File.OpenRead(path);
      return new OriginOpjuParser(stream);
    }

    internal static void ExpectWorksheet(OriginOpjuParser parser, double[] expectedA, double[] expectedB)
    {
      Assert.Equal("4.3683", parser.FormatVersion);
      var book = Assert.Single(parser.Books);
      Assert.Equal("Book1", book.Name);
      Assert.True(string.IsNullOrEmpty(book.LongName));
      Assert.Equal("Folder1", book.FolderName);
      var sheet = Assert.Single(book.Sheets);
      Assert.Equal("Sheet1", sheet.Name);
      Assert.Equal(2, sheet.Columns.Count);

      double[][] expectedValues = [expectedA, expectedB];
      SpreadColumnType[] roles = [SpreadColumnType.X, SpreadColumnType.Y];
      for (int i = 0; i < sheet.Columns.Count; ++i)
      {
        var column = sheet.Columns[i];
        Assert.Equal(((char)('A' + i)).ToString(), column.Name);
        Assert.Equal(ValueType.TextNumeric, column.ValueType);
        Assert.Equal(roles[i], column.ColumnType);
        Assert.Equal(6.7, column.Width, 1E-6);
        Assert.Empty(column.LongName);
        Assert.Empty(column.Unit);
        Assert.Empty(column.Comment);
        Assert.True(column.Data.Count >= expectedValues[i].Length);
        for (int row = 0; row < expectedValues[i].Length; ++row)
        {
          Assert.True(column.Data[row].IsDouble, $"Column {column.Name}, row {row}: expected a number.");
          Assert.Equal(expectedValues[i][row], column.Data[row].AsDouble());
        }
        for (int row = expectedValues[i].Length; row < column.Data.Count; ++row)
          Assert.True(column.Data[row].IsCellEmpty, $"Column {column.Name}, row {row}: expected an empty cell.");
      }
    }
  }
}
