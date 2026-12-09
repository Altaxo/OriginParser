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
  /// <summary>Tests parsing of the creation and modification date of a window across OPJU fixtures.</summary>
  public class TestVariationsOfCreationDate
  {
    /// <summary>Checks that the dates of the window description are read into the book.</summary>
    /// <remarks>
    /// <para>
    /// The dates stand inside the description of the window, in the child record with tag <c>0x86</c>, as two
    /// little-endian doubles. Those doubles are Origin date values: they count the days since the unix epoch in the
    /// Julian numbering Origin uses for date column values too, so <c>2440587</c> names the unix epoch and an integer
    /// value names midnight. The fraction of the day is the time of day, hence the seconds are stored as well - the
    /// reference file holds <c>2461381.7298495369</c>, which names 17:30:59. The dates are stored to the whole second;
    /// the double determines the timestamp only to about ten microseconds, so its sub-second digits are noise.
    /// </para>
    /// <para>
    /// The stored value names no time zone: it is the calendar time the application displays, i.e. the local time of
    /// the machine that wrote the project. The expected values therefore are compared by their calendar time only, and
    /// only to the minute, because the application shows the dates to the minute only.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("OneBookOneSheetTwoColumns.opju", "2026-12-07T17:30:00+01:00", "2026-12-07T17:30:00+01:00")]
    [InlineData("OneBookOneSheetTwoColumns_MD.opju", "2026-12-07T17:30:00+01:00", "2026-12-09T11:52:00+01:00")]
    [InlineData("OneBookOneSheetTwoColumns_1.opju", "2026-12-07T17:32:00+01:00", "2026-12-07T17:46:00+01:00")]
    [InlineData("OneBookOneSheetTwoColumns_2.opju", "2026-12-07T17:38:00+01:00", "2026-12-07T17:48:00+01:00")]
    public void ExpectDates(string shortFileName, string expectedCreationDateString, string expectedModificationDateString)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "CreationDate", shortFileName);
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("4.3683", parser.FormatVersion);

      Assert.Single(parser.Books);
      var book = parser.Books[0];
      Assert.Equal("Book1", book.Name); // named 'Book1'
      Assert.Empty(book.LongName);
      Assert.Equal("Folder1", book.FolderName);


      Assert.Single(book.Sheets);
      var sheet = book.Sheets[0];
      Assert.Equal("Sheet1", sheet.Name);
      var columns = sheet.Columns;
      Assert.Equal(2, columns.Count);

      var expectedCreationDate = DateTimeOffset.Parse(expectedCreationDateString);
      var expectedModificationDate = DateTimeOffset.Parse(expectedModificationDateString);

      AssertCalendarTimeIsWithinAMinute(book.CreationDate, expectedCreationDate);
      AssertCalendarTimeIsWithinAMinute(book.ModificationDate, expectedModificationDate);

      // The stored values carry the seconds, which the application does not show. Rounded to whole seconds the
      // decoded times are still never the exact minute named by the expected values, so nothing behind the minute
      // is lost by the parser.
      Assert.NotEqual(expectedCreationDate.DateTime, RoundToSecond(book.CreationDate));
      Assert.NotEqual(expectedModificationDate.DateTime, RoundToSecond(book.ModificationDate));

      // The application stores the dates of a window to the whole second; the sub-second digits of the decoded value
      // are only the noise of the double that holds the date value.
      AssertWholeSecond(book.CreationDate);
      AssertWholeSecond(book.ModificationDate);

      Assert.True(book.ModificationDate >= book.CreationDate);
      Assert.Empty(parser.Matrices);
      Assert.Empty(parser.Graphs);
    }

    /// <summary>Rounds a recovered timestamp to the whole second.</summary>
    static DateTime RoundToSecond(DateTimeOffset value)
      => new DateTime((long)Math.Round(value.Ticks / (double)TimeSpan.TicksPerSecond) * TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);

    /// <summary>Asserts that a recovered timestamp names a whole second.</summary>
    static void AssertWholeSecond(DateTimeOffset value)
    {
      Assert.InRange((value.DateTime - RoundToSecond(value)).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>Compares the calendar time the parser recovered with the calendar time the application shows.</summary>
    /// <remarks>
    /// The parser reports the stored value with the zero offset because it names no time zone, whereas the expected
    /// value carries the offset of the machine the project was written on. Comparing the instants would therefore
    /// compare different clock readings, so the comparison is made on the calendar times.
    /// </remarks>
    static void AssertCalendarTimeIsWithinAMinute(DateTimeOffset actual, DateTimeOffset expected)
    {
      Assert.InRange((actual.DateTime - expected.DateTime).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }
  }
}
