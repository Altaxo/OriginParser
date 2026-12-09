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
  /// <summary>Tests parsing of worksheet spread-column designations.</summary>
  public class TestVariationsOfGroupNumbers
  {
    /// <summary>Checks that each dataset retains its expected worksheet column designation.</summary>
    [Theory]
    [InlineData("OneBookOneSheetEightColumns.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetEightColumns_2GroupsAtB.opju", SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetEightColumns_2GroupsAtC.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetEightColumns_2GroupsAtH.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.Y, SpreadColumnType.X)]
    [InlineData("OneBookOneSheetEightColumns_4Groups.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.X, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetEightColumns_8Groups.opju", SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X, SpreadColumnType.X)]
    public void ExpectSpreadColumnType(string shortFileName, SpreadColumnType expectedSpreadColumnType0, SpreadColumnType expectedSpreadColumnType1, SpreadColumnType expectedSpreadColumnType2, SpreadColumnType expectedSpreadColumnType3, SpreadColumnType expectedSpreadColumnType4, SpreadColumnType expectedSpreadColumnType5, SpreadColumnType expectedSpreadColumnType6, SpreadColumnType expectedSpreadColumnType7)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "GroupNumber", shortFileName);
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("4.3683", parser.FormatVersion);

      Assert.Single(parser.Books);
      var book = parser.Books[0];
      Assert.Equal("Book1", book.Name);
      Assert.Empty(book.LongName);
      Assert.Equal("Folder1", book.FolderName);

      Assert.Single(book.Sheets); // with one sheet inside
      var sheet = book.Sheets[0];
      Assert.Equal("Sheet1", sheet.Name);

      Assert.NotNull(sheet.Columns); // with the expected number of columns
      Assert.Equal(8, sheet.Columns.Count);

      for (int i = 0; i < 8; i++)
      {
        var column = sheet.Columns[i];
        Assert.Equal("" + (char)('A' + i), column.Name); // the columns short names are expected to be A, B, C, D, E, F, G, H, I for the first 9 columns
        Assert.Equal(ValueType.TextNumeric, column.ValueType); // the expected column types are checked

        Assert.Equal(6.7, column.Width, 1E-6); // the columns width is expected to be 6.7 for all columns
        Assert.Empty(column.LongName);
        Assert.Empty(column.Unit);
        Assert.Empty(column.Comment);

        Assert.NotNull(column.Data);
        Assert.True(column.Data.Count >= 2);
        Assert.Equal(i + 1, column.Data[0].AsDouble()); // the first row of each column is expected to contain the column number (1..8)
        Assert.Equal("" + (char)('A' + i), column.Data[1].AsString()); // the second row of each column is expected to contain the column letter (A..H ) 


        var expectedColumnType = i switch
        {
          0 => expectedSpreadColumnType0,
          1 => expectedSpreadColumnType1,
          2 => expectedSpreadColumnType2,
          3 => expectedSpreadColumnType3,
          4 => expectedSpreadColumnType4,
          5 => expectedSpreadColumnType5,
          6 => expectedSpreadColumnType6,
          7 => expectedSpreadColumnType7,
          _ => throw new InvalidOperationException("Unexpected column index: " + i),
        };

        Assert.Equal(expectedColumnType, column.ColumnType); // the expected column types are checked
      }
    }
  }
}
