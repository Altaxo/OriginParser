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
using System.Numerics;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Tests decoding of complex-valued numeric worksheet data.</summary>
  public class TestVariationsOfNumericComplexContent
  {
    /// <summary>Fixture names, starting rows, and expected values for the complex-content cases.</summary>
    private (string fileName, int start, Complex[] expectedContent)[] _expected =
        {
            ("OneBookOneSheetOneColumn.opju", 0,  new Complex[] { }),
            ("OneBookOneSheetOneColumn_5RowsAt14.opju", 14,  new Complex[] { new Complex(1e3, -1e-3), new Complex(0, -1), new Complex(1e66, -1e-33), new Complex(-1e66, 1e66), new Complex(-1e200, -1e77) }),
            ("OneBookOneSheetOneColumn_5RowsAt34.opju", 34,  new Complex[] { new Complex(234,567), new Complex(234,566), new Complex(234,565), new Complex(234,564), new Complex(234,563) }),
            ("OneBookOneSheetOneColumn_6xConstAt0.opju", 0,  new Complex[] { new Complex(735, 999),new Complex(735, 999),new Complex(735, 999),new Complex(735, 999),new Complex(735, 999),new Complex(735, 999)}),
            ("OneBookOneSheetOneColumn_10RowsAt0.opju", 0,  new Complex[] { new Complex(1, 0), new Complex(2, 1), new Complex(3, -2), new Complex(4, 3), new Complex(5, -4),new Complex(-1, 0), new Complex(-2, 1), new Complex(-3, -2), new Complex(-4, 3), new Complex(-5, -4) }),
            };

    /// <summary>Checks decoded complex values and their row positions for every fixture.</summary>
    [Fact]
    public void ExpectContent()
    {
      foreach (var (shortFileName, start, expectedContent) in _expected)
      {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumericComplexContent", shortFileName);
        using var stream = File.OpenRead(path);
        var parser = new OriginOpjuParser(stream);
        Assert.Equal("4.3683", parser.FormatVersion);

        Assert.Single(parser.Books);
        var book = parser.Books[0];
        Assert.Equal("Book1", book.Name);
        Assert.Equal("Ößberg", book.LongName);
        Assert.Equal("Meßfolder", book.FolderName);

        Assert.Single(book.Sheets); // with one sheet inside
        var sheet = book.Sheets[0];
        Assert.Equal("Äalesund", sheet.Name);

        Assert.Single(sheet.Columns); // with the expected number of columns
        var column = sheet.Columns[0];

        Assert.Equal("A", column.Name); // the columns short names are expected to be A, B, C, D, E, F, G, H, I for the first 9 columns
        Assert.Equal(ValueType.Numeric, column.ValueType); // the expected column types are checked
        Assert.Equal(DeserializedDataType.Complex, column.DeserializedDataType); // the expected column types are checked
        Assert.Equal(SpreadColumnType.X, column.ColumnType);
        Assert.Equal(6.7, column.Width, 1E-6); // the columns width is expected to be 6.7 for all columns
        Assert.Empty(column.LongName);
        Assert.Empty(column.Unit);
        Assert.Empty(column.Comment);


        Assert.NotNull(column.Data);
        Assert.NotNull(column.ImaginaryData);
        Assert.Equal(column.Data.Count, column.ImaginaryData.Count);
        Assert.True(column.Data.Count >= start + expectedContent.Length, $"Expected at least {start + expectedContent.Length} decoded rows, got {column.Data.Count}.");

        for (int row = 0; row < start; row++)
        {
          var actual = column.Data[row];
          Assert.True(actual.IsCellEmpty, $"Row {row}: is expected to be empty, but is {actual}");
          Assert.True(double.IsNaN(column.ImaginaryData[row]));
        }

        for (int i = 0, row = start; i < expectedContent.Length; i++, row++)
        {
          var actual = column.Data[row];
          Assert.True(actual.IsDouble, $"Row {row}: expected a numeric value.");
          AssertAreEqual(expectedContent[i].Real, actual.AsDouble(), 1e-7, 0);
          AssertAreEqual(expectedContent[i].Imaginary, column.ImaginaryData[row], 1e-7, 0);
        }

        for (int row = start + expectedContent.Length; row < column.Data.Count; row++)
        {
          var actual = column.Data[row];
          Assert.True(actual.IsCellEmpty, $"Row {row}: expected an empty cell, but is {actual}.");
          Assert.True(double.IsNaN(column.ImaginaryData[row]));
        }
      }
    }

    /// <summary>Asserts that two values differ by no more than the absolute and relative tolerances.</summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="relativeAccuracy">The relative tolerance multiplier.</param>
    /// <param name="absoluteAccurcy">The absolute tolerance.</param>
    static void AssertAreEqual(double expected, double actual, double relativeAccuracy, double absoluteAccurcy)
    {
      var allowedDiff = Math.Abs(absoluteAccurcy) + Math.Abs(relativeAccuracy * expected);
      Assert.True(Math.Abs(expected - actual) <= allowedDiff, $"Expected {expected} but got {actual}. Allowed difference: {allowedDiff}");
    }
  }
}
