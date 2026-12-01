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
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin.Tests
{
    /// <summary>Tests heuristic parsing of Origin OPJU project headers, records, images, and candidates.</summary>
    public class OriginOpjuParserTest
    {
        /// <summary>Retrieves the parser's private matrix dimension candidates for verification.</summary>
        /// <param name="parser">The parser containing the candidates.</param>
        /// <returns>The candidate names and their inferred row and column counts.</returns>
        private static (string Name, int? Rows, int? Columns)[] GetMatrixDimensions(OriginOpjuParser parser)
        {
            var field = typeof(OriginOpjuParser).GetField("_matrixCandidates", BindingFlags.NonPublic | BindingFlags.Instance)!;
            return ((System.Collections.IEnumerable)field.GetValue(parser)!).Cast<object>().Select(candidate =>
            {
                var type = candidate.GetType();
                return ((string)type.GetProperty("Name")!.GetValue(candidate)!,
            (int?)type.GetProperty("NumberOfRows")!.GetValue(candidate),
            (int?)type.GetProperty("NumberOfColumns")!.GetValue(candidate));
            }).ToArray();
        }

        private static object? GetPartialModelProperty(object instance, string name)
        {
            for (var type = instance.GetType(); type is not null; type = type.BaseType)
            {
                var property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property is not null)
                    return property.GetValue(instance);
            }
            throw new InvalidOperationException($"Property {name} was not found on the partial model.");
        }

        private static object[] GetUnassociatedColumns(OriginOpjuParser parser)
        {
            return ((System.Collections.IEnumerable)GetPartialModelProperty(parser, "UnassociatedColumns")!).Cast<object>().ToArray();
        }

        private static object[] GetModelItems(object instance, string name)
        {
            return ((System.Collections.IEnumerable)GetPartialModelProperty(instance, name)!).Cast<object>().ToArray();
        }

        private static object[] GetDatasetColumns(OriginOpjuParser parser)
        {
            return GetModelItems(parser, "Books")
                .SelectMany(book => GetModelItems(book, "Sheets"))
                .SelectMany(sheet => GetModelItems(sheet, "Columns"))
                .Concat(GetUnassociatedColumns(parser)).ToArray();
        }

        private static string GetVariationPath(string fileName)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "SysVariations", fileName + ".opju");
        }

        private static byte[] RenameVariationDatasets(string fileName, params (string Original, string Replacement)[] names)
        {
            var source = File.ReadAllBytes(GetVariationPath(fileName));
            using var stream = new MemoryStream(source);
            var parser = new OriginOpjuParser(stream);
            var columns = GetDatasetColumns(parser);
            foreach (var (original, replacement) in names)
            {
                var column = Assert.Single(columns.Where(candidate => (string?)GetPartialModelProperty(candidate, "DatasetName") == original));
                var records = ((System.Collections.IEnumerable)GetPartialModelProperty(column, "DescriptorRecords")!).Cast<OriginOpjuParser.IRecord>();
                var nameRecord = Assert.Single(records.OfType<OriginOpjuParser.TLVRecord>().Where(record => record.Text == original));
                var replacementBytes = Encoding.UTF8.GetBytes(replacement);
                Assert.Equal(nameRecord.Payload.Length, replacementBytes.Length);
                replacementBytes.CopyTo(source, nameRecord.Offset + 2);
            }
            return source;
        }






        /// <summary>Checks that a project without any preview image has neither an image table nor PNG records.</summary>
        /// <param name="fileName">The fixture file name below the <c>SysVariations</c> folder.</param>
        /// <remarks>
        /// The <c>PrvwOPJU</c> marker is written even for projects that only hold notes windows; for those the
        /// 8 byte image table pointer behind the marker is null instead of an offset.
        /// </remarks>
        [Theory]
        [InlineData(@"NumberOfWindows\OneNote.opju")]
        [InlineData(@"NumberOfWindows\TwoNotes.opju")]
        public void ReadsWithoutPreviewImages(string fileName)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", fileName);
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            var parser = new OriginOpjuParser(stream);

            Assert.Empty(parser.Records.OfType<OriginOpjuParser.PngRecord>());
            Assert.Empty(parser.Records.OfType<OriginOpjuParser.ImageTable>());

            var marker = Assert.Single(parser.Records.OfType<OriginOpjuParser.TLVRecord>(), record => record.Payload.Span.StartsWith("PrvwOPJU"u8));
            Assert.Equal(0UL, BinaryPrimitives.ReadUInt64LittleEndian(marker.Payload.Span.Slice(8, 8)));

            // As in the projects with images, every body byte must belong to exactly one record.
            int position = parser.BodyOffset + 7;
            foreach (var record in parser.Records)
            {
                Assert.Equal(position, record.Offset);
                Assert.True(record.NextOffset > record.Offset);
                position = record.NextOffset;
            }
            Assert.Equal(bytes.Length, position);
        }


        /// <summary>Checks that the unnamed parent records of a real project are recognized with their own framing.</summary>
        /// <remarks>
        /// The length byte of a parent record counts one byte more than its content, so the record behind a parent
        /// starts at <c>Offset + 1 + length</c>. The fixture below is the file the hand written analysis in
        /// <c>RecordParsing.md</c> is based on; the recognized parents are the five dataset descriptions and the five
        /// column format descriptions of the sheet, plus two further records with the same framing.
        /// </remarks>
        [Fact]
        public void ReadsParentRecordsOfRealProject()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", @"ColumnComment\OneBookOneSheetFiveColumns_A_B_C_D_E.opju");
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            var parser = new OriginOpjuParser(stream);

            var parents = parser.Records.OfType<OriginOpjuParser.ParentRecord>().ToArray();
            Assert.Equal(new int[] { 0xE5, 0x15A, 0x1DB, 0x24F, 0x2D1, 0x58C, 0x974, 0xAAC, 0xB0E, 0xB6D, 0xBCE, 0xC31 }, parents.Select(record => record.Offset).ToArray());

            // A parent record is closed by its last child record, and its children are nested inside it.
            Assert.All(parents, parent =>
            {
                Assert.Equal((byte)0x80, parent.Tag);
                Assert.Equal(parent.ContentEnd, parent.Children[^1].NextOffset);
                Assert.All(parent.Children, child => Assert.DoesNotContain(parser.Records, record => record.Offset == child.Offset));
            });

            var datasetDescription = parents[0];
            Assert.Equal(0x33, datasetDescription.DeclaredLength);
            Assert.Equal(0x119, datasetDescription.ContentEnd);
            Assert.Equal(new byte[] { 0x03, 0x00, 0x00, 0x01 }, datasetDescription.SubHeader.ToArray());
            Assert.Equal(10, datasetDescription.Children.Count);

            // The byte at the content end is not part of the parent: it is the tag of the value block envelope.
            var behind = Assert.Single(parser.Records, record => record.Offset == datasetDescription.ContentEnd);
            var envelope = Assert.IsType<OriginOpjuParser.ValueBlockEnvelopeRecord>(behind);
            Assert.Equal((byte)0x9B, envelope.Tag);
            Assert.Equal(0x1F, envelope.AnnouncedLength);

            var formatDescription = parents[^5];
            Assert.Equal(0xAAC, formatDescription.Offset);
            Assert.Equal(0x2F, formatDescription.DeclaredLength);
            Assert.Equal(new byte[] { 0x01, 0x10 }, formatDescription.SubHeader.ToArray());

            // The parent header occupies only its own bytes, so the body stays an exact partition.
            int position = parser.BodyOffset + 7;
            foreach (var record in parser.Records)
            {
                Assert.Equal(position, record.Offset);
                Assert.True(record.NextOffset > record.Offset);
                position = record.NextOffset;
            }
            Assert.Equal(bytes.Length, position);
        }






        /// <summary>Checks that scanning resumes after opaque bytes when four consecutive candidate records follow.</summary>
        [Fact]
        public void ReadsCandidateRecordsAndResynchronizesAcrossOpaqueData()
        {
            var header = Encoding.ASCII.GetBytes("CPYUA 4.3380 3\n");
            // Place an opaque gap between an initial text record and four records used for resynchronization.
            byte[] body = [0x22, 0x01, 0x6c, 0xc0, 0x11, 0x01, 0x04,
        0x82, 0x04, (byte)'T', (byte)'e', (byte)'s', (byte)'t',
        0x00, 0x01,
        0x80, 0x01, 0x01, 0x81, 0x01, 0x02, 0x82, 0x01, 0x03, 0x83, 0x01, 0x04];
            using var stream = new MemoryStream(header.Concat(body).ToArray());
            var parser = new OriginOpjuParser(stream);

            Assert.Equal(6, parser.Records.Count);
            Assert.True(parser.Records[0] is OriginOpjuParser.TLVRecord);
            Assert.True(parser.Records[1] is OriginOpjuParser.UnknownRegionRecord);

            Assert.Equal(5, parser.Records.OfType<OriginOpjuParser.TLVRecord>().Count());
            Assert.Equal("Test", Assert.Single(parser.Records.OfType<OriginOpjuParser.TLVRecord>().Where(r => r.Text is not null)).Text);
            var gap = Assert.Single(parser.Records.OfType<OriginOpjuParser.UnknownRegionRecord>());
            Assert.Equal(header.Length + 7 + 6, gap.Offset);
            Assert.Equal(2, gap.Length);
            Assert.Empty(parser.SheetNameCandidates);
        }

        /// <summary>Checks that a parent record ends at its content end and not at the end of a plain record of the same length.</summary>
        [Fact]
        public void ReadsParentRecordAndKeepsRecordBehindIt()
        {
            var header = Encoding.ASCII.GetBytes("CPYUA 4.3380 3\n");
            // The parent declares 0x0F: its content is 14 bytes wide, i.e. the sub-header 03 00 00 01 and three child
            // records. The plain candidate rule would end the record one byte later and swallow the record behind it.
            byte[] body = [0x22, 0x01, 0x6c, 0xc0, 0x11, 0x01, 0x04,
        0x80, 0x0F, 0x03, 0x00, 0x00, 0x01, 0x80, 0x01, 0x01, 0x81, 0x01, 0x02, 0x82, 0x02, 0x03, 0x04,
        0x83, 0x01, 0x05];
            using var stream = new MemoryStream(header.Concat(body).ToArray());
            var parser = new OriginOpjuParser(stream);

            int parentOffset = header.Length + 7;
            var parent = Assert.Single(parser.Records.OfType<OriginOpjuParser.ParentRecord>());
            Assert.Equal(parentOffset, parent.Offset);
            Assert.Equal((byte)0x80, parent.Tag);
            Assert.Equal(0x0F, parent.DeclaredLength);
            Assert.Equal(new byte[] { 0x03, 0x00, 0x00, 0x01 }, parent.SubHeader.ToArray());
            Assert.Equal(parentOffset + 16, parent.ContentEnd);
            Assert.Equal(parentOffset + 16, parent.NextOffset);

            // The children are nested inside the parent, so the parent is a single entry of the top level record list.
            Assert.Equal(new int[] { parentOffset + 6, parentOffset + 9, parentOffset + 12 }, parent.Children.Select(record => record.Offset).ToArray());
            Assert.Equal(2, parser.Records.Count);

            var behind = parser.Records[^1];
            Assert.Equal(parent.ContentEnd, behind.Offset);
            Assert.Equal((byte)0x83, Assert.IsType<OriginOpjuParser.TLVRecord>(behind).Tag);
        }

        /// <summary>Checks that sheet candidates require complete signatures and printable names.</summary>
        [Fact]
        public void SheetNameCandidatesRequireCompletePrintableSignatures()
        {
            var header = Encoding.ASCII.GetBytes("CPYUA 4.3380 3\n");
            // Include a valid name, a nonprintable name, and a truncated signature.
            byte[] body = [0x22, 0x01, 0x6c, 0xc0, 0x11, 0x01, 0x04,
        0x94, 0x04, 0xff, 0xff, 0x01, 0x00, 0x03, (byte)'A', (byte)'B', (byte)'C', 0x0a, 0x00, 0x40, 0x01,
        0x94, 0x04, 0xff, 0xff, 0x01, 0x00, 0x03, (byte)'A', 0x00, (byte)'C', 0x0a, 0x00, 0x40, 0x01,
        0x94, 0x04, 0xff, 0xff, 0x01, 0x00, 0x03, (byte)'X', (byte)'Y', (byte)'Z', 0x0a, 0x00];
            using var stream = new MemoryStream(header.Concat(body).ToArray());
            var parser = new OriginOpjuParser(stream);

            var candidate = Assert.Single(parser.SheetNameCandidates);
            Assert.Equal("ABC", candidate.Name);
            Assert.Equal(header.Length + 14, candidate.Offset);
            Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]);
            Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[1]);
        }

        /// <summary>Checks that sheet-like signatures embedded inside other records do not become candidates.</summary>
        [Fact]
        public void SheetNameCandidatesIgnoreSignaturesInsideOtherRecords()
        {
            var header = Encoding.ASCII.GetBytes("CPYUA 4.3380 3\n");
            // Put one signature inside a TLV payload and another inside an opaque region.
            byte[] body = [0x22, 0x01, 0x6c, 0xc0, 0x11, 0x01, 0x04,
        0x80, 0x0e, 0x94, 0x04, 0xff, 0xff, 0x01, 0x00, 0x03, (byte)'A', (byte)'B', (byte)'C', 0x0a, 0x00, 0x40, 0x01,
        0x00, 0x94, 0x04, 0xff, 0xff, 0x01, 0x00, 0x03, (byte)'X', (byte)'Y', (byte)'Z', 0x0a, 0x00, 0x40, 0x01];
            using var stream = new MemoryStream(header.Concat(body).ToArray());
            var parser = new OriginOpjuParser(stream);

            Assert.Equal(2, parser.Records.Count);
            Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]);
            Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[1]);
            Assert.Empty(parser.SheetNameCandidates);
        }

        /// <summary>Checks that malformed sheet-name regions are rejected after a valid marker.</summary>
        [Fact]
        public void SheetNameCandidatesRejectMalformedNameRegions()
        {
            var header = Encoding.ASCII.GetBytes("CPYUA 4.3380 3\n");
            byte[] rootAndMarker = [0x22, 0x01, 0x6c, 0xc0, 0x11, 0x01, 0x04, 0x94, 0x04, 0xff, 0xff, 0x01, 0x00];
            // Test nonprintable, truncated, incorrectly suffixed, and empty names.
            byte[][] invalidRegions = [
              [0x03, (byte)'A', 0x00, (byte)'C', 0x0a, 0x00, 0x40, 0x01],
        [0x03, (byte)'A', (byte)'B', (byte)'C', 0x0a, 0x00],
        [0x03, (byte)'A', (byte)'B', (byte)'C', 0x0a, 0x00, 0x20, 0x01],
        [0x00, 0x0a, 0x00, 0x40, 0x01]
            ];
            foreach (var region in invalidRegions)
            {
                using var stream = new MemoryStream(header.Concat(rootAndMarker).Concat(region).ToArray());
                var parser = new OriginOpjuParser(stream);
                Assert.Empty(parser.SheetNameCandidates);
            }
        }



        [Theory]
        [InlineData("Änderung", -1, 0)]
        [InlineData("Änderung", 0, 0xff)]
        [InlineData("Änderung", 9, 0xff)]
        [InlineData("Revision", -2, 0xa5)]
        [InlineData("Revision", -30, 2)]
        public void KeepsWorksheetSheetNamesUnresolvedWhenMetadataIsIncomplete(string name, int offset, byte replacement)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfSheets", "OneBookOneSheetTwoColumns_3MoreSheets.opju");
            var source = File.ReadAllBytes(path);
            using var originalStream = new MemoryStream(source);
            var original = new OriginOpjuParser(originalStream);
            Assert.Equal(new[] { "Änderung", "Revision", "Riskmanagement", "Meßordner" },
                Assert.Single(original.Books).Sheets.Select(sheet => sheet.Name).ToArray());
            var candidate = Assert.Single(original.SheetNameCandidates, item => item.Name == name);
            source[candidate.Offset + offset] = replacement;

            using var modifiedStream = new MemoryStream(source);
            var modified = new OriginOpjuParser(modifiedStream);
            var sheets = Assert.Single(modified.Books).Sheets;
            Assert.Equal(4, sheets.Count);
            Assert.All(sheets, sheet =>
            {
                Assert.Empty(sheet.Name);
                Assert.Equal(2, sheet.Columns.Count);
            });
        }

        [Fact]
        public void ReadsWorksheetNameFromPrimaryHeaderNotItsRepeatedDisplayMetadata()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfSheets", "OneBookOneSheetTwoColumns_3MoreSheets.opju");
            var source = File.ReadAllBytes(path);
            using var originalStream = new MemoryStream(source);
            var candidate = Assert.Single(new OriginOpjuParser(originalStream).SheetNameCandidates, item => item.Name == "Meßordner");
            var replacement = Encoding.UTF8.GetBytes("NewSheet04");
            Assert.Equal(Encoding.UTF8.GetByteCount(candidate.Name), replacement.Length);
            replacement.CopyTo(source, candidate.Offset);

            using var modifiedStream = new MemoryStream(source);
            var sheets = Assert.Single(new OriginOpjuParser(modifiedStream).Books).Sheets;
            Assert.Equal(new[] { "Änderung", "Revision", "Riskmanagement", "NewSheet04" },
                sheets.Select(sheet => sheet.Name).ToArray());
        }


        [Theory]
        [InlineData("Book1_A@2147483648")]
        [InlineData("Book1_A@999999999999999999999999")]
        [InlineData("Book1_A@-1")]
        [InlineData("Book1_A@+2")]
        public void RejectsUnrepresentableOrSignedSheetOrdinals(string name)
        {
            var parse = typeof(OriginOpjuParser).GetMethod("TryParseWorksheetDatasetName", BindingFlags.Static | BindingFlags.NonPublic)!;
            object?[] arguments = [name, null, null, 0];
            Assert.False((bool)parse.Invoke(null, arguments)!);
        }

        [Fact]
        public void LeavesTextNumericBlankRepresentationUnresolved()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "TextNumericContent", "OneBookOneSheetOneColumnOneBlankTwo.opju");
            using var stream = File.OpenRead(path);
            var column = Assert.Single(new OriginOpjuParser(stream).Books[0].Sheets[0].Columns);
            Assert.NotNull(column.Data);
            Assert.True(column.Data[1].IsEmpty);
            Assert.Equal(1d, column.Data[0].AsDouble());
            Assert.Equal(2d, column.Data[2].AsDouble());
            Assert.NotNull(GetPartialModelProperty(column, "CandidateData"));
        }





        [Fact]
        public void DecodesDoubleOneBitDifferenceExactly()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumericDoubleContent", "OneBookOneSheetOneDoubleColumnOneOneBitDifference.opju");
            using var stream = File.OpenRead(path);
            var column = Assert.Single(new OriginOpjuParser(stream).Books[0].Sheets[0].Columns);
            Assert.NotNull(column.Data);
            Assert.Equal(BitConverter.DoubleToInt64Bits(1.0) + 1, BitConverter.DoubleToInt64Bits(column.Data[1].AsDouble()));
            Assert.True(double.IsNaN(column.Data[2].AsDouble()));
        }

        [Fact]
        public void DecodesDoublePredictorAcrossRepeatedValues()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumericDoubleContent", "OneBookOneSheetOneDoubleColumnTwoRepeatedRuns.opju");
            using var stream = File.OpenRead(path);
            var column = Assert.Single(new OriginOpjuParser(stream).Books[0].Sheets[0].Columns);
            Assert.NotNull(column.Data);
            Assert.Equal(new[] { 1.0, 1.0, 2.0, 2.0 }, column.Data.Take(4).Select(value => value.AsDouble()).ToArray());
            Assert.All(column.Data.Skip(4), value => Assert.True(double.IsNaN(value.AsDouble())));
            Assert.NotNull(GetPartialModelProperty(column, "CandidateData"));
        }





        [Fact]
        public void CandidateDataCannotCrossIndexedImages()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "OneWorksheet.opju"); using var stream = File.OpenRead(path);
            var parser = new OriginOpjuParser(stream);
            int imageIndex = Enumerable.Range(0, parser.Records.Count).First(index => parser.Records[index] is OriginOpjuParser.PngRecord);
            var image = parser.Records[imageIndex];
            var precedingRecord = parser.Records[imageIndex - 1];
            Assert.Equal(image.Offset, precedingRecord.NextOffset);

            var copy = typeof(OriginOpjuParser).GetMethod("TryCopyRecordBytes", BindingFlags.NonPublic | BindingFlags.Instance)!;
            object?[] beforeImage = [imageIndex - 1, image.Offset - 1, 1, null];
            Assert.True((bool)copy.Invoke(parser, beforeImage)!);
            object?[] crossingImage = [imageIndex - 1, image.Offset - 1, 2, null];
            Assert.False((bool)copy.Invoke(parser, crossingImage)!);
            Assert.Null(crossingImage[3]);
        }

        /// <summary>Checks that invalid or incomplete OPJU headers are rejected.</summary>
        /// <param name="content">The malformed ASCII header and root bytes.</param>
        [Theory]
        [InlineData("")]
        [InlineData("CPYUA 4.3380 3")]
        [InlineData("CPYA 4.3380 3\n1234567")]
        [InlineData("CPYUA 4.3380 invalid\n1234567")]
        [InlineData("CPYUA 4.3380 3\n123456")]
        public void RejectsInvalidOrTruncatedHeaders(string content)
        {
            using var stream = new MemoryStream(Encoding.ASCII.GetBytes(content));
            Assert.Throws<InvalidDataException>(() => new OriginOpjuParser(stream));
        }
    }
}
