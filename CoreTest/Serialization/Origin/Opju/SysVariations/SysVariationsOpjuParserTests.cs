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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using ItemType = Altaxo.Serialization.Origin.Opju.OriginOpjuParser.ValueBlockItemType;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{

  /// <summary>
  /// Contains tests that test files in the SysVariations folder
  /// </summary>
  public class SysVariationsOpjuParserTests
  {
    /// <summary>Locates the directory containing the OPJU test fixtures.</summary>
    /// <returns>The path to the versioned fixture directory.</returns>
    static string GetTestFilesDirectory()
    {
      var path = AppDomain.CurrentDomain.BaseDirectory;

      // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
      while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
      {
        path = Directory.GetParent(path)?.FullName;
      }

      return Path.Combine(path, "Serialization", "Origin", "TestFiles", "4.3683");
    }


    /// <summary>Parses a fixture file and returns its record sequence.</summary>
    /// <param name="relativePath">The fixture path relative to the test-fixture directory.</param>
    /// <returns>The records in the fixture.</returns>
    static IReadOnlyList<OriginOpjuParser.IRecord> ParseFixtureFile(string relativePath)
    {
      var file = Path.Combine(GetTestFilesDirectory(), relativePath);
      using var stream = File.OpenRead(file);
      var parser = new OriginOpjuParser();
      var records = parser.ParseIntoRecords(stream);
      Assert.Equal("4.3683", parser.FormatVersion);
      return records;
    }

    /// <summary>Reads the bytes of a fixture file so that a test can corrupt them before parsing.</summary>
    static byte[] ReadFixtureBytes(string relativePath) => File.ReadAllBytes(Path.Combine(GetTestFilesDirectory(), relativePath));

    /// <summary>Parses project bytes that a test modified.</summary>
    static IReadOnlyList<OriginOpjuParser.IRecord> ParseBytes(byte[] data)
    {
      using var stream = new MemoryStream(data);
      return new OriginOpjuParser().ParseIntoRecords(stream);
    }

    /// <summary>Parses a fixture file and returns the parser, so that a test can inspect the DOM it built.</summary>
    static OriginOpjuParser ParseFixture(string relativePath)
    {
      var file = Path.Combine(GetTestFilesDirectory(), relativePath);
      using var stream = File.OpenRead(file);
      var parser = new OriginOpjuParser();
      parser.ParseIntoRecords(stream);
      Assert.Equal("4.3683", parser.FormatVersion);
      return parser;
    }

    /// <summary>
    /// All data columns of a project follow each other directly, so the end of the section is recognized by the zero
    /// padding behind the run of the last column: a record tag is never zero, and the padding is closed by the fixed
    /// terminator 00 00 00 00 00 0A 00. This fixture holds the three data columns Book1_A, Book1_B and Book1_C.
    /// </summary>
    [Fact]
    public void DataColumnsAreReadUntilTheSectionTerminator()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "DeserializedDataType", "OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju"));

      var blocks = records.OfType<OriginOpjuParser.ValueBlockRecord>().ToList();
      Assert.Equal(3, blocks.Count);
      Assert.Equal(new[] { ItemType.Int32, ItemType.Double, ItemType.Double }, blocks.Select(b => b.Item.ItemType));
      Assert.All(blocks, b => Assert.Equal(0x18, records.OfType<OriginOpjuParser.TLVRecord>().First(r => r.NextOffset == b.Offset).Payload.Length));

      // The final column's four empty trailer records precede the fixed data-column terminator.
      // Behind the terminator the window section starts, so more unknown regions may follow.
      var terminator = records.OfType<OriginOpjuParser.UnknownRegionRecord>()
          .First(r => r.Payload.Span.SequenceEqual(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }));
      Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, terminator.Payload.ToArray());
    }

    /// <summary>
    /// The window section follows the data column section, so the book that the dataset names already exists when the
    /// description of its window is read: the description adds the metadata of the window instead of a second book.
    /// </summary>
    [Fact]
    public void WindowDescriptionRefinesTheBookOfTheDatasets()
    {
      var parser = ParseFixture("OneWorksheet.opju");

      var book = Assert.Single(parser.Books);
      Assert.Equal("Book1", book.Name);
      Assert.Equal(new[] { "A", "B" }, book.Sheets[0].Columns.Select(c => c.Name));
      Assert.NotEqual(default, book.CreationDate);
      Assert.True(book.ModificationDate >= book.CreationDate);
    }

    /// <summary>
    /// The run behind a value block holds a fixed number of variable-length-prefixed records instead of a single record
    /// and a zero spacer, so every one of them has to be framed correctly: turning one of the empty records of the run
    /// into a record that announces bytes makes the parser look for its closing line feed and reject the file.
    /// </summary>
    [Fact]
    public void CorruptedValueBlockTrailerRecordIsRejected()
    {
      var data = ReadFixtureBytes(@"SysVariations\ValueType\OneBookOneSheetThreeDoubleColumns_Numeric_Binary_Numeric.opju");
      var records = ParseBytes(data);
      var block = records.OfType<OriginOpjuParser.ValueBlockRecord>().First(candidate =>
          records.OfType<OriginOpjuParser.TLVRecord>().Any(envelope => envelope.NextOffset == candidate.Offset && envelope.Tag == 0x8B));

      var trailer = records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>()
          .Where(record => record.Offset >= block.NextOffset).Take(4).ToList();
      Assert.Equal(4, trailer.Count);
      Assert.Equal(block.NextOffset, trailer[0].Offset);
      Assert.All(trailer, record => Assert.Equal(1, record.Payload.Length));

      data[trailer[2].Offset] = 0x01;

      var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains("variable run length record", ex.Message);
    }



    /// <summary>
    /// A project without any data column holds the terminator of the data column section alone, so no value block is
    /// read and the section is closed immediately. The window section of this project is empty as well, and it is
    /// closed by the very same terminator directly behind the one of the data column section.
    /// </summary>
    [Fact]
    public void ProjectWithoutDataColumnsHoldsTheSectionTerminatorAlone()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfFolders", "NoFolder.opju"));

      Assert.Empty(records.OfType<OriginOpjuParser.ValueBlockRecord>());
      Assert.Empty(records.OfType<OriginOpjuParser.WindowRecord>());

      var terminators = records.OfType<OriginOpjuParser.UnknownRegionRecord>().Where(r => r.Payload.Length == 7).ToList();
      Assert.Equal(2, terminators.Count);
      Assert.All(terminators, t => Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, t.Payload.ToArray()));
      Assert.Equal(terminators[0].NextOffset, terminators[1].Offset);
    }

    /// <summary>
    /// The six zero bytes and the 0A byte that close the note and folder section are what tells the end of the section
    /// apart from the description of another notes window, so a broken terminator leaves the section unterminated.
    /// </summary>
    [Fact]
    public void NoteSectionWithoutTerminatorIsRejected()
    {
      var data = ReadFixtureBytes(Path.Combine("SysVariations", "NumberOfWindows", "TwoNotes.opju"));
      var terminator = Assert.Single(ParseBytes(data).OfType<OriginOpjuParser.NoteSectionTerminatorRecord>());

      data[terminator.Offset + 6] = 0x00;

      var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains("terminator of the note and folder section", ex.Message);
    }

    /// <summary>
    /// The envelope in front of the first value block of this fixture holds the filler 22 22 22 22 22 22 22 22 instead
    /// of a byte count, so the end of the block follows from its items alone: the kind byte 05, the number of items 39
    /// as a variable length integer, the run control value 4E announcing 39 equal values, and the repeated value 0
    /// stored as a variable length integer of a single byte - not as the four bytes of the element width.
    /// </summary>
    [Fact]
    public void ValueBlockWithoutDeclaredLengthIsBoundedByItsItems()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "DeserializedDataType", "OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju"));

      var block = records.OfType<OriginOpjuParser.ValueBlockRecord>().First();
      Assert.Equal(ItemType.Int32, block.Item.ItemType);
      Assert.Equal(4, block.Item.ElementWidth);
      Assert.Equal(39u, block.ItemCount);
      Assert.Equal(new byte[] { 0x0A, 0x05, 0x27, 0x4E, 0x00 }, block.Payload.ToArray());

      // The envelope directly in front of the block announces no length at all.
      var envelope = Assert.Single(records.OfType<OriginOpjuParser.TLVRecord>(), r => r.NextOffset == block.Offset);
      Assert.Equal((byte)0x9B, envelope.Tag);
      Assert.Equal(0x18, envelope.Payload.Length);
      Assert.Equal(0x2222222222222222L, BitConverter.ToInt64(envelope.Payload.ToArray(), 8));
      Assert.Equal(envelope.NextOffset, block.Offset);

        // The four length-prefixed records behind the block are separate records; only the first one holds anything.
        var trailer = records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>()
            .Where(record => record.Offset >= block.NextOffset).Take(4).ToList();
        Assert.Equal(4, trailer.Count);
        Assert.Equal(block.NextOffset, trailer[0].Offset);
        Assert.Equal(new byte[] { 0x02, 0x01, 0x00, 0x0A }, trailer[0].Payload.ToArray());
        Assert.All(trailer.Skip(1), record => Assert.Equal(new byte[] { 0x00 }, record.Payload.ToArray()));
      }

    /// <summary>Checks that a supported value-block envelope is followed by the expected run of four length records.</summary>
    [Theory]
    [InlineData(@"SysVariations\DeserializedDataType\OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju", (byte)0x9B)]
    [InlineData(@"SysVariations\ValueType\OneBookOneSheetThreeDoubleColumns_Numeric_TextNumeric_Numeric.opju", (byte)0x9D)]
    [InlineData(@"SysVariations\ValueType\OneBookOneSheetThreeDoubleColumns_Numeric_Binary_Numeric.opju", (byte)0x8B)]
    [InlineData(@"SysVariations\TextNumericContent\OneBookOneSheetOneColumn_FourStrings.opju", (byte)0x95)]
    public void ValueBlockIsFollowedByFourLengthPrefixedRecords(string file, byte envelopeTag)
    {
      var records = ParseFixtureFile(file);
      var block = records.OfType<OriginOpjuParser.ValueBlockRecord>()
          .First(candidate => records.OfType<OriginOpjuParser.TLVRecord>().Any(envelope => envelope.NextOffset == candidate.Offset && envelope.Tag == envelopeTag));
      var trailer = records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>()
          .Where(record => record.Offset >= block.NextOffset).Take(4).ToList();

      Assert.Equal(4, trailer.Count);
      Assert.Equal(block.NextOffset, trailer[0].Offset);
      var run = trailer[0];
      if (envelopeTag == 0x9B)
        Assert.Equal(new byte[] { 0x02, 0x01, 0x00, 0x0A }, run.Payload.ToArray());
      else if (envelopeTag is 0x9D or 0x8B)
        Assert.Equal(new byte[] { 0x00 }, run.Payload.ToArray());
      else
      {
        Assert.True(run.Payload.Length > 2);
        Assert.Equal((byte)0x0A, run.Payload.Span[^1]);
      }

      // The three records behind the first one are empty in every fixture the corpus shows.
      Assert.All(trailer.Skip(1), record => Assert.Equal(new byte[] { 0x00 }, record.Payload.ToArray()));
    }

    /// <summary>
    /// The child record that names the application which wrote the project tells the kind of a window: a graph holds
    /// the name alone, so the only window of this fixture becomes a graph while no book and no matrix appears.
    /// </summary>
    [Fact]
    public void GraphWindowBecomesGraphOfTheDOM()
    {
      var parser = ParseFixture(Path.Combine("SysVariations", "NumberOfWindows", "OneGraph.opju"));

      var graph = Assert.Single(parser.Graphs);
      Assert.Equal("Valencia", graph.Name);
      Assert.Equal(2026, graph.CreationDate.Year);
      Assert.True(graph.ModificationDate > graph.CreationDate);
      Assert.Empty(parser.Books);
      Assert.Empty(parser.Matrices);
    }

    /// <summary>
    /// A notes window is not described by a window description: its name and its text stand in the note and folder
    /// section behind the window section, where one entry per notes window follows the window section. The declared
    /// length of the description of an entry ends one byte before the name record of the entry, so the tag byte of the
    /// name record is the last byte the declared length counts.
    /// </summary>
    [Theory]
    [InlineData(@"SysVariations\NumberOfWindows\OneNote.opju", "Lenja")]
    [InlineData(@"SysVariations\NumberOfWindows\TwoNotes.opju", "Lenja,Lissabon")]
    [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet_OneNote.opju", "Lenja")]
    [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet_OneMatrixOneWorksheetOneNote.opju", "Lenja")]
    public void NotesOfTheProjectAreReadInFileOrder(string file, string expectedNames)
    {
      var records = ParseFixtureFile(file);
      var notes = records.OfType<OriginOpjuParser.NoteRecord>().ToList();

      Assert.Equal(expectedNames.Split(','), notes.Select(n => n.Name));
      Assert.All(notes, note => Assert.True(note.NextOffset <= records.First(r => r is OriginOpjuParser.ResultsLogRecord).Offset, file + ": a notes entry stands behind the entry of the results log."));
    }

    /// <summary>
    /// The entry of a notes window holds its name and its text, both framed by their byte count and closed by a
    /// single 0A byte, and the block that closes the entry behind them. The text keeps the line feeds it holds in the
    /// file, and the byte count of the name and of the text counts their terminating zero byte.
    /// </summary>
    [Fact]
    public void NoteEntryHoldsNameAndTextOfTheNotesWindow()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfWindows", "OneNote.opju"));
      var note = Assert.Single(records.OfType<OriginOpjuParser.NoteRecord>());

      Assert.Equal("Lenja", note.Name);
      // The line feeds of the text are stored as they are: two lines of this note are closed by CRLF, the third by
      // LF alone.
      Assert.Equal("Kassel\r\nThis is the note window L_e_n_j_a\nThis is content inside the notes window:\r\nHere a second line.", note.Text);

      // The entry is one record: its description, its name, its text and the closing block of 63 bytes.
      Assert.Equal(0x80, note.Tag);
      Assert.Equal(new byte[] { 0x3D }, note.Payload.Span[^63..^62].ToArray());
      Assert.Equal(new byte[] { 0x00, 0x0A }, note.Payload.Span[^2..].ToArray());
    }

    /// <summary>
    /// The notes entries of the section are recognized by their description, whose payload starts with 01. The tag byte
    /// of the name record is the last byte the declared length of the description counts, so replacing it leaves an
    /// entry whose name is nowhere to be found.
    /// </summary>
    [Fact]
    public void NoteEntryWithoutNameRecordIsRejected()
    {
      var data = ReadFixtureBytes(Path.Combine("SysVariations", "NumberOfWindows", "OneNote.opju"));
      var note = Assert.Single(ParseBytes(data).OfType<OriginOpjuParser.NoteRecord>());

      // The declared length of the description is stored in a single byte behind its tag, and the tag byte of the
      // name record is the last byte it counts.
      data[note.Offset + 1 + data[note.Offset + 1]] = 0x80;

      var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains("name record", ex.Message);
    }

    /// <summary>
    /// The project tree is the only place that names the folders of the project and the books, matrices, graphs and
    /// notes they hold, so it is also the place where the sheet names of a project are declared. Its marker introduces
    /// the block behind the byte count of the block.
    /// </summary>
    [Fact]
    public void ProjectTreeIsIntroducedByItsMarker()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfFolders", "TwoFoldersOneSubfolder.opju"));
      var tree = Assert.Single(records.OfType<OriginOpjuParser.ProjectTreeRecord>());

      Assert.Equal(new byte[] { 0x0A, 0x80, 0x06, 0x04, 0xDE, 0x36, 0x10, 0x03, 0x89 }, tree.Payload.Span[4..13].ToArray());
    }

    /// <summary>The header immediately behind the project tree is a 3-byte or 4-byte file trailer header.</summary>
    [Theory]
    [InlineData("OneEmptyWorksheet_OneFigure.opju", 0xA8D9)]
    [InlineData("OneEmptyWorksheet_OneGraph.opju", 0x2EDA)]
    public void ExactA2ParentIncludesClosingTag(string file, int offset)
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfWindows", file));
      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(records.Single(record => record.Offset == offset));

      Assert.Contains(parent.Children, child => child is OriginOpjuParser.ImplicitLengthTLVRecord implicitRecord && implicitRecord.Tag == 0xA2);
    }

    [Fact]
    public void ChunkedTLVRecordCombinesContinuationChunks()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneLayout.opju"));
      var record = Assert.Single(records.OfType<OriginOpjuParser.ChunkedTLVRecord>());

      Assert.Equal(0x3112, record.Offset);
      Assert.Equal(0x8F, record.Tag);
      Assert.Equal(new[] { 0x7F, 0x7F, 0x7F, 0x56 }, record.ChunkLengths.ToArray());
      Assert.Equal(0x32EA, record.NextOffset);
      Assert.Equal(0x1D3, record.Payload.Length);
    }

    [Fact]
    public void CompressedGraphSettingsCanBeFollowedByChunkedTwoByteTag()
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneFunction.opju"));

      var compressed = Assert.IsType<OriginOpjuParser.GraphCompressedSettingsRecord>(records.Single(record => record.Offset == 0x28D9));
      Assert.Equal(0x5F5u, compressed.UncompressedLength);
      Assert.Equal(0xB7, compressed.CompressedData.Length);
      Assert.Equal(0x2995, compressed.NextOffset);

      var chunked = Assert.IsType<OriginOpjuParser.ChunkedTwoByteTLVRecord>(records.Single(record => record.Offset == 0x2995));
      Assert.Equal(0xB3, chunked.Tag);
      Assert.Equal(0x01, chunked.SecondTag);
      Assert.Equal(new[] { 0x7F, 0x32 }, chunked.ChunkLengths.ToArray());
      Assert.Equal(0xB1, chunked.Payload.Length);
      Assert.Equal(0x2A4A, chunked.NextOffset);
    }

    [Theory]
    [InlineData("TwoNotes.opju", 3, new byte[] { 0x6A, 0x01, 0x08 })]
    [InlineData("OneGraph.opju", 4, new byte[] { 0xD4, 0x0D, 0x01, 0x08 })]
    public void ProjectTreeIsFollowedByFileTrailerHeader(string file, int length, byte[] bytes)
    {
      var records = ParseFixtureFile(Path.Combine("SysVariations", "NumberOfWindows", file));
      var trailer = Assert.Single(records.OfType<OriginOpjuParser.FileTrailerHeaderRecord>());

      Assert.Contains(records, record => record.NextOffset == trailer.Offset);
      Assert.Equal(length, trailer.Payload.Length);
      Assert.Equal(bytes, trailer.Payload.ToArray());
    }

    /// <summary>
    /// The window section follows the data column section directly. Every window of the project is described by a
    /// record with tag 80 whose declared length is above the largest length of a plain record, whose payload starts
    /// with the name field &lt;length&gt; 00 00 &lt;name&gt; and whose run of child records ends in a trailing block
    /// that is closed by the record 8B (or 9B) 04 FF 7F 00 00.
    /// </summary>
    [Theory]
    [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet.opju", "Biro", 1)]
    [InlineData(@"SysVariations\NumberOfWindows\OneGraph.opju", "Valencia", 1)]
    [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet_OneMatrixOneWorksheet.opju", "Aachen", 3)]
    public void EveryWindowOfTheProjectIsDescribed(string file, string firstWindowName, int windowCount)
    {
      var records = ParseFixtureFile(file);
      var windows = records.OfType<OriginOpjuParser.WindowRecord>().ToList();

      Assert.Equal(windowCount, windows.Count);
      Assert.Equal(firstWindowName, windows[0].Name);

      // Every description is a record with tag 80, and the descriptions follow each other in file order.
      Assert.All(windows, window => Assert.Equal(0x80, window.Tag));
      Assert.True(windows.Zip(windows.Skip(1)).All(pair => pair.First.NextOffset < pair.Second.Offset), file + ": the window descriptions do not follow each other in file order.");

      foreach (var window in windows)
      {
        Assert.True(window.Payload.Length is > 0x60 and <= 0x7f);

        // The child records are plain records that all fit into the description.
        Assert.True(window.Children.Count >= 4);
        Assert.All(window.Children, child => Assert.True(child.Offset >= window.Offset + 2 && child.NextOffset <= window.NextOffset));

        // The description ends with the closing record, including its final zero byte.
        Assert.True(window.Payload.Span[^6] is 0x8B or 0x9B);
        Assert.Equal(new byte[] { 0x04, 0xFF, 0x7F, 0x00, 0x00 }, window.Payload.Span[^5..].ToArray());
      }

      var ordered = records.ToList();
      var indexOfFirstWindow = ordered.IndexOf(windows[0]);
      Assert.True(indexOfFirstWindow > 0);
      Assert.True(ordered[indexOfFirstWindow - 1].NextOffset <= windows[0].Offset);
    }

    /// <summary>Formula datasets retain their calculated values and the raw expression in the worksheet area.</summary>
    [Theory]
    [InlineData("FormulaInA", "B*B*(B-4)")]
    [InlineData("FormulaInB", "(A-3)*15+A/2")]
    public void FormulaColumnsPreserveValuesAndRawExpression(string variant, string expression)
    {
      var parser = ParseFixture($@"SysVariations\ColumnFormula\OneBookOneSheetTwoColumns_{variant}.opju");
      var book = Assert.Single(parser.Books);
      Assert.Equal("Book1", book.Name);
      var sheet = Assert.Single(book.Sheets);
      Assert.Equal("Sheet1", sheet.Name);
      Assert.Equal(new[] { "A", "B" }, sheet.Columns.Select(column => column.Name));
      Assert.All(sheet.Columns, column => Assert.Equal(ValueType.TextNumeric, column.ValueType));

      var expectedA = variant == "FormulaInA" ? new[] { 147.0, 72, 25, 0, -9, -8, -3 } : new[] { 1.0, 2, 3, 4, 5, 6, 7 };
      var expectedB = variant == "FormulaInB" ? new[] { -29.5, -14, 1.5, 17, 32.5, 48, 63.5 } : new[] { 7.0, 6, 5, 4, 3, 2, 1 };
      Assert.Equal(expectedA, sheet.Columns[0].Data.Take(7).Select(value => value.AsDouble()));
      Assert.Equal(expectedB, sheet.Columns[1].Data.Take(7).Select(value => value.AsDouble()));
      var encodedExpression = System.Text.Encoding.ASCII.GetBytes(expression);
      Assert.Contains(parser.Records, record => record.Payload.Span.IndexOf(encodedExpression) >= 0);
    }

    [Theory]
    [InlineData("length", "invalid length")]
    [InlineData("terminator", "not terminated")]
    [InlineData("encoding", "not valid UTF-8")]
    [InlineData("name", "was not found")]
    public void MalformedFormulaEntryIsRejected(string corruption, string expectedMessage)
    {
      var data = ReadFixtureBytes(@"SysVariations\ColumnFormula\OneBookOneSheetTwoColumns_FormulaInA.opju");
      int expression = data.AsSpan().IndexOf("B*B*(B-4)"u8);
      Assert.True(expression > 8);
      switch (corruption)
      {
        case "length": data[expression - 1] = 0x7f; break;
        case "terminator": data[expression + 10] = 1; break;
        case "encoding": data[expression] = 0xff; break;
        case "name": data[expression - 8] = (byte)'B'; break;
      }
      var error = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains(expectedMessage, error.Message);
    }

    [Fact]
    public void FormulaEntryDecodesUtf8()
    {
      var data = ReadFixtureBytes(@"SysVariations\ColumnFormula\OneBookOneSheetTwoColumns_FormulaInA.opju");
      int expression = data.AsSpan().IndexOf("B*B*(B-4)"u8);
      Assert.True(expression >= 0);
      data[expression] = 0xc2;
      data[expression + 1] = 0xb5;
      using var stream = new MemoryStream(data);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("\u00b5B*(B-4)", Assert.Single(Assert.Single(parser.Books).Sheets).Columns[0].Formula);
    }

    /// <summary>Sparkline themes are bounded and preserved while worksheet values and designations remain readable.</summary>
    [Theory]
    [InlineData("SparklinesRow", false)]
    [InlineData("SparklinesInA", true)]
    [InlineData("SparklinesInB", true)]
    [InlineData("SparklinesInAB", true)]
    public void SparklineSheetsPreserveValuesAndRawTheme(string variant, bool hasTheme)
    {
      var parser = ParseFixture($@"SysVariations\SparkLines\OneBookOneSheetTwoColumns_{variant}.opju");
      var sheet = Assert.Single(Assert.Single(parser.Books).Sheets);
      Assert.Equal("Sheet1", sheet.Name);
      Assert.Equal(new[] { "A", "B" }, sheet.Columns.Select(column => column.Name));
      Assert.Equal(new[] { 1.0, 2, 3, 4, 5, 6, 7 }, sheet.Columns[0].Data.Take(7).Select(value => value.AsDouble()));
      Assert.Equal(new[] { 7.0, 6, 5, 4, 3, 2, 1 }, sheet.Columns[1].Data.Take(7).Select(value => value.AsDouble()));
      Assert.Equal(new[] { SpreadColumnType.X, SpreadColumnType.Y }, sheet.Columns.Select(column => column.ColumnType));

      var sheetName = Assert.Single(parser.Records.OfType<OriginOpjuParser.SheetNameRecord>());
      var themes = parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>()
          .Where(record => record.Payload.Span.IndexOf("XFTHEME_SPARKLINES"u8) >= 0).ToArray();
      if (hasTheme)
      {
        var theme = Assert.Single(themes);
        Assert.Equal(sheetName.NextOffset, theme.Offset);
        Assert.Equal(0x0A, theme.Payload.Span[^1]);
        var original = ReadFixtureBytes($@"SysVariations\SparkLines\OneBookOneSheetTwoColumns_{variant}.opju");
        Assert.Equal(original[theme.Offset..theme.NextOffset], theme.Payload.ToArray());
        Assert.True(theme.NextOffset < Assert.Single(parser.Records.OfType<OriginOpjuParser.PngRecord>()).Offset);
      }
      else
        Assert.Empty(themes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowHeaderInsideSparklineThemeDoesNotSplitTheWorksheet(bool multibyteLength)
    {
      const string file = @"SysVariations\SparkLines\OneBookOneSheetTwoColumns_SparklinesInA.opju";
      var original = ParseFixture(file);
      var theme = Assert.Single(original.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>(),
          record => record.Payload.Span.IndexOf("XFTHEME_SPARKLINES"u8) >= 0);
      var data = ReadFixtureBytes(file);
      byte[] header = multibyteLength
          ? [0x80, 0x87, 0x01, 0x07, 0x00, 0x00, .. "Book2"u8]
          : [0x80, 0x77, 0x07, 0x00, 0x00, .. "Book2"u8];
      header.CopyTo(data, theme.Offset + 64);

      var parser = new OriginOpjuParser();
      parser.ParseIntoRecords(data);

      Assert.Equal("Book1", Assert.Single(parser.Records.OfType<OriginOpjuParser.WindowRecord>()).Name);
      var retained = Assert.IsType<OriginOpjuParser.VariableLengthPrefixedRecord>(
          parser.Records.Single(record => record.Offset == theme.Offset));
      Assert.Equal(theme.NextOffset, retained.NextOffset);
      Assert.Equal(data[theme.Offset..theme.NextOffset], retained.Payload.ToArray());
      Assert.Equal(2, Assert.Single(Assert.Single(parser.Books).Sheets).Columns.Count);
    }

    [Fact]
    public void ParallelParsingKeepsRegularRecordsUnfilled()
    {
      var data = ReadFixtureBytes(@"SysVariations\SparkLines\OneBookOneSheetTwoColumns_SparklinesInA.opju");
      System.Threading.Tasks.Parallel.For(0, 32, _ =>
      {
        var parser = new OriginOpjuParser();
        parser.ParseIntoRecords(data);
        var window = Assert.Single(parser.Records.OfType<OriginOpjuParser.WindowRecord>());
        Assert.False(window.FilledFlag);
        Assert.All(window.Children, record => Assert.False(record.FilledFlag));
        Assert.All(parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>(),
            record => Assert.False(record.FilledFlag));
        Assert.False(Assert.Single(parser.Records.OfType<OriginOpjuParser.SheetNameRecord>()).FilledFlag);
      });
    }

    /// <summary>A theme cannot extend across the preview image, even if its claimed terminator is present.</summary>
    [Fact]
    public void SparklineThemeWithInvalidLengthIsRejected()
    {
      const string file = @"SysVariations\SparkLines\OneBookOneSheetTwoColumns_SparklinesInA.opju";
      var data = ReadFixtureBytes(file);
      var parser = ParseFixture(file);
      var theme = Assert.Single(parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>(),
          record => record.Payload.Span.IndexOf("XFTHEME_SPARKLINES"u8) >= 0);
      var image = Assert.Single(parser.Records.OfType<OriginOpjuParser.PngRecord>());
      Assert.Equal(2, theme.NumberOfLengthBytes);
      // The PNG signature itself contains 0A, so this claimed terminator does not corrupt the image.
      var terminator = image.Offset + 5;
      Assert.Equal(0x0A, data[terminator]);
      var length = terminator - theme.Offset - 2;
      Assert.InRange(length, 128, 16383);
      data[theme.Offset] = (byte)(0x80 | (length & 0x7f));
      data[theme.Offset + 1] = (byte)(length >> 7);
      var error = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains("reaches beyond the window area", error.Message);
    }

    /// <summary>A sparkline theme with a damaged closing byte is rejected rather than skipped.</summary>
    [Fact]
    public void SparklineThemeWithInvalidTerminatorIsRejected()
    {
      const string file = @"SysVariations\SparkLines\OneBookOneSheetTwoColumns_SparklinesInA.opju";
      var data = ReadFixtureBytes(file);
      var parser = ParseFixture(file);
      var theme = Assert.Single(parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>(),
          record => record.Payload.Span.IndexOf("XFTHEME_SPARKLINES"u8) >= 0);
      data[theme.NextOffset - 1] = 0;
      var error = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
      Assert.Contains("not closed by 0A", error.Message);
    }

    /// <summary>
    /// A project that holds nothing but notes or folder windows has neither a preview image nor an image table, so the
    /// eight bytes behind the preview marker are zero. That is a missing table, not a truncated one.
    /// </summary>
    [Theory]
    [InlineData(@"SysVariations\NumberOfFolders\NoFolder.opju")]
    [InlineData(@"SysVariations\NumberOfWindows\OneNote.opju")]
    public void ProjectWithoutPreviewImageHoldsNoImageTable(string file)
    {
      var records = ParseFixtureFile(file);

      var pointer = Assert.Single(records.OfType<OriginOpjuParser.ImageTableOffsetRecord>());
      Assert.Equal(new byte[8], pointer.Payload.ToArray());
      Assert.Empty(records.OfType<OriginOpjuParser.ImageTableRecord>());
      Assert.Empty(records.OfType<OriginOpjuParser.PngRecord>());
    }

    /// <summary>
    /// A project whose windows are notes or folders is not described by a window description. Its window section holds
    /// nothing but the terminator that also closes the data column section, so the section is empty.
    /// </summary>
    [Theory]
    [InlineData(@"SysVariations\NumberOfFolders\NoFolder.opju")]
    [InlineData(@"SysVariations\NumberOfFolders\OneFolder.opju")]
    [InlineData(@"SysVariations\NumberOfFolders\TwoFoldersTwoSubfoldersOneSubfolder.opju")]
    [InlineData(@"SysVariations\NumberOfWindows\OneNote.opju")]
    [InlineData(@"SysVariations\NumberOfWindows\TwoNotes.opju")]
    public void ProjectWithoutWindowDescriptionsHasAnEmptyWindowSection(string file)
    {
      var records = ParseFixtureFile(file);

      Assert.Empty(records.OfType<OriginOpjuParser.WindowRecord>());

      var terminators = records.OfType<OriginOpjuParser.UnknownRegionRecord>().Where(r => r.Payload.ToArray().AsSpan().SequenceEqual(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 })).ToList();
      Assert.Equal(2, terminators.Count);
      Assert.Equal(terminators[0].NextOffset, terminators[1].Offset);
    }

  }
}
