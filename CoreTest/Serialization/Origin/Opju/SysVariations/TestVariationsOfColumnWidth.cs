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
  /// <summary>Tests parsing of worksheet column widths across OPJU fixtures.</summary>
  public class TestVariationsOfColumnWidth
  {
    /// <summary>Checks that both worksheet columns retain their expected widths.</summary>
    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju", 31, 17)]
    [InlineData("OneBookOneSheetTwoColumns_A29.opju", 29, 17)]
    [InlineData("OneBookOneSheetTwoColumns_A33_B19.opju", 33, 19)]
    [InlineData("OneBookOneSheetTwoColumns_B27.opju", 31, 27)]
    public void ExpectWidth(string shortFileName, double widthA, double widthB)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "ColumnWidth", shortFileName);
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("4.3683", parser.FormatVersion);

      Assert.Single(parser.Books);
      var book = parser.Books[0];
      Assert.Equal("Biro", book.Name);
      Assert.Equal("Bauerfeind", book.LongName);
      Assert.Equal("Überlingen", book.FolderName);

      Assert.Single(book.Sheets);
      var sheet = book.Sheets[0];
      Assert.Equal("Änderung", sheet.Name);
      var columns = sheet.Columns;
      Assert.Equal(2, columns.Count);

      // column names
      var columnA = columns[0];
      Assert.Equal("A", columnA.Name);
      var columnB = columns[1];
      Assert.Equal("B", columnB.Name);

      // column widths
      Assert.Equal(ValueType.TextNumeric, columnA.ValueType);
      Assert.Equal(SpreadColumnType.X, columnA.ColumnType);
      Assert.Equal(widthA, columnA.Width);
      Assert.Equal("", columnA.LongName);
      Assert.Equal("", columnA.Unit);
      Assert.Equal("In sheet Änderung", columnA.Comment);
      Assert.True(columnA.Data.Count >= 6);
      Assert.Equal(1.0, columnA.Data[0]);
      Assert.Equal(2.0, columnA.Data[1]);
      Assert.Equal(3.0, columnA.Data[2]);
      Assert.Equal("A", columnA.Data[3]);
      Assert.Equal("B", columnA.Data[4]);
      Assert.Equal("C", columnA.Data[5]);
      for (int i = 6; i < columnA.Data.Count; i++) { Assert.True(columnA.Data[i].IsCellEmpty, $"Cell A[{i}] contains {columnA.Data[i]}"); }

      Assert.Equal(ValueType.Numeric, columnB.ValueType);
      Assert.Equal(DeserializedDataType.Double, columnB.DeserializedDataType);
      Assert.Equal(SpreadColumnType.Y, columnB.ColumnType);
      Assert.Equal(widthB, columnB.Width);
      Assert.Equal("", columnB.LongName);
      Assert.Equal("", columnB.Unit);
      Assert.Equal("In sheet Änderung", columnB.Comment);
      Assert.True(columnB.Data.Count >= 7);
      Assert.Equal(4.0, columnB.Data[0]);
      Assert.Equal(5.0, columnB.Data[1]);
      Assert.Equal(6.0, columnB.Data[2]);
      Assert.Equal(4.0, columnB.Data[3]);
      Assert.Equal(5.0, columnB.Data[4]);
      Assert.Equal(6.0, columnB.Data[5]);
      Assert.Equal(7.0, columnB.Data[6]);
      for (int i = 7; i < columnB.Data.Count; i++) { Assert.True(columnB.Data[i].IsCellEmpty, $"Cell B[{i}] contains {columnB.Data[i]}"); }
    }

    /// <summary>Checks that widths are read in column order from mixed scanner layouts.</summary>
    [Fact]
    public void ReadsDistinctWidthsFromMixedScannerLayoutsInColumnOrder()
    {
      var bytes = ReadMixedLayoutFixture();
      // The first two widths use the combined layout; the third uses the standard layout.
      Assert.Equal(0x43, bytes[0xB18]);
      Assert.Equal(0x43, bytes[0xB4C]);
      Assert.Equal(0x43, bytes[0xB7B]);
      bytes[0xB18] = 44;
      bytes[0xB4C] = 45;
      bytes[0xB7B] = 46;

      using var stream = new MemoryStream(bytes);
      var columns = Assert.Single(Assert.Single(new OriginOpjuParser(stream).Books).Sheets).Columns;
      Assert.Equal(9, columns.Count);
      Assert.Equal(4.4, columns[0].Width, 1E-6);
      Assert.Equal(4.5, columns[1].Width, 1E-6);
      Assert.Equal(4.6, columns[2].Width, 1E-6);
      for (int i = 3; i < columns.Count; i++)
        Assert.Equal(6.7, columns[i].Width, 1E-6);
    }



    /// <summary>Reads the fixture containing both combined and standard scanner layouts.</summary>
    /// <returns>The fixture's project bytes.</returns>
    private static byte[] ReadMixedLayoutFixture()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "IndexOfXColumn", "OneBookOneSheetNineDoubleColumnsXAtC.opju");
      return File.ReadAllBytes(path);
    }
  }
}

