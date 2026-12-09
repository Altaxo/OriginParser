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
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Tests the described worksheet properties in the sparkline variations.</summary>
  public class TestVariationsOfSparkline
  {
    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju", false)]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesRow.opju", false)]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInA.opju", true)]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInB.opju", true)]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInAB.opju", true)]
    public void ExpectContentAndMetadata(string shortFileName, bool hasSparklineTheme)
    {
      var parser = TwoColumnVariationAssertions.Parse("SparkLines", shortFileName);
      TwoColumnVariationAssertions.ExpectWorksheet(parser, [1, 2, 3, 4, 5, 6, 7], [7, 6, 5, 4, 3, 2, 1]);

      var themes = parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>()
          .Where(record => record.Payload.Span.IndexOf("XFTHEME_SPARKLINES"u8) >= 0).ToArray();
      if (hasSparklineTheme)
        Assert.Single(themes);
      else
        Assert.Empty(themes);
    }

    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesRow.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInA.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInB.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInAB.opju")]
    public void ExpectNoFormulaCommands(string shortFileName)
    {
      var parser = TwoColumnVariationAssertions.Parse("SparkLines", shortFileName);
      var columns = Assert.Single(Assert.Single(parser.Books).Sheets).Columns;
      Assert.All(columns, column => { Assert.Null(column.Command); Assert.Null(column.Formula); });
    }

    [Theory(Skip = "Worksheet display row capacity is not decoded yet.")]
    [InlineData("OneBookOneSheetTwoColumns.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesRow.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInA.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInB.opju")]
    [InlineData("OneBookOneSheetTwoColumns_SparklinesInAB.opju")]
    public void ExpectWorksheetRowCapacity(string shortFileName)
    {
      var parser = TwoColumnVariationAssertions.Parse("SparkLines", shortFileName);
      Assert.Equal(39, Assert.Single(Assert.Single(parser.Books).Sheets).RowCount);
    }

    // Sparkline row visibility and per-column graphics are not exposed by the OPJU model yet.
  }
}
