using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin
{
    public class TestOriginOpjuColumnData
    {
        public static IEnumerable<object[]> FixtureFiles => Directory.EnumerateFiles(FixtureDirectory, "*.opju", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new object[] { Path.GetRelativePath(FixtureDirectory, path) });

        [Theory]
        [MemberData(nameof(FixtureFiles))]
        public void DatasetSectionsDecodeWithoutWindowMetadata(string relativePath)
        {
            var parser = ParseDatasetSection(File.ReadAllBytes(Path.Combine(FixtureDirectory, relativePath)));
            var blocks = parser.Records.OfType<OriginOpjuRecordParser.ValueBlockRecord>().ToArray();
            var columns = parser.Books.SelectMany(book => book.Sheets).SelectMany(sheet => sheet.Columns)
                .Concat(parser.Matrices.SelectMany(matrix => matrix.Datasets)).ToArray();

            Assert.Equal(blocks.Length, columns.Length);
            for (int i = 0; i < blocks.Length; ++i)
            {
                Assert.Equal((int)blocks[i].ItemCount, columns[i].NumRows);
                Assert.InRange(columns[i].Data.Count, 0, columns[i].NumRows);
            }
        }

        [Fact]
        public void SingletonStringsCanAlternateWithNumbersAndReferenceRuns()
        {
            var parser = ParseDatasetSection(ReadFixture("TwoWorksheets.opju"));
            var book = Assert.Single(parser.Books, book => book.Name == "Book2");
            var columns = Assert.Single(book.Sheets).Columns;

            Assert.Equal(new[] { "1,1", "2,2", "3,3" }, columns[0].Data.Select(value => value.AsString()));
            Assert.Equal(3, columns[1].Data.Count);
            Assert.Equal("4,4", columns[1].Data[0].AsString());
            Assert.Equal(5.5, columns[1].Data[1].AsDouble());
            Assert.Equal("6,6", columns[1].Data[2].AsString());
        }

        [Fact]
        public void StringReferenceRunsCanIncludeBlanks()
        {
            var parser = ParseDatasetSection(ReadFixture("WksThreeGroups.opju"));
            var book = Assert.Single(parser.Books, book => book.Name == "Text");
            var columns = Assert.Single(book.Sheets).Columns;

            foreach (var column in columns.Where(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber))
            {
                Assert.Equal(new[] { "Hallo", "Ola" }, column.Data.Select(value => value.AsString()));
            }
            Assert.Equal(5, columns.Count(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber));
        }

        [Fact]
        public void APoolCanContainOnlyOneString()
        {
            var parser = ParseDatasetSection(ReadFixture("WksDifferentNumericColumns.opju"));
            var column = Assert.Single(Assert.Single(parser.Books).Sheets).Columns[0];

            Assert.Equal(2, column.Data.Count);
            Assert.Equal("Text", column.Data[0].AsString());
            Assert.Equal(1.5, column.Data[1].AsDouble());
        }

        [Fact]
        public void ReferenceRunsCanRepeatStringsAndKeepInternalBlanks()
        {
            byte[] data = [0x0A, 0x04, 5, 0xFF, 0xFF, 4, 1, 4, 1, 3, 0, 5, 1, 0, 1, 0xCE, 0xFA];
            var values = DecodeTextNumericBlock(data, 5);

            Assert.Equal(5, values.Count);
            Assert.Equal("4,4", values[0].AsString());
            Assert.Equal("4,4", values[1].AsString());
            Assert.True(values[2].IsEmpty);
            Assert.Equal("6,6", values[3].AsString());
            Assert.Equal("4,4", values[4].AsString());
        }

        [Fact]
        public void LiteralReferenceCountsCanUseMultipleBytes()
        {
            byte[] data = [0x0A, 0x04, 65, 0xFF, 0xFF, 65, 1, 0x81, 1, .. Enumerable.Repeat((byte)1, 65), 0xCE, 0xFA];
            var values = DecodeTextNumericBlock(data, 65);

            Assert.Equal(65, values.Count);
            Assert.All(values, value => Assert.Equal("4,4", value.AsString()));
        }

        [Theory]
        [InlineData(0x2C0, 2, "invalid string offset")]
        [InlineData(0x2CA, 0, "run control")]
        [InlineData(0x2EB, 0x23, "LZ4")]
        [InlineData(0x2EE, 0xFF, "decompressed length")]
        [InlineData(0x302, 0, "LZ4 match")]
        [InlineData(0x305, 0xFF, "UTF-8")]
        [InlineData(0x311, 1, "terminator")]
        public void InvalidReferencesAndCompressedPoolsAreRejected(int offset, byte replacement, string diagnostic)
        {
            var data = ReadFixture("TwoWorksheets.opju");
            data[offset] = replacement;

            var error = Assert.Throws<InvalidDataException>(() => ParseDatasetSection(data));
            Assert.Contains(diagnostic, error.Message);
        }

        static List<Variant> DecodeTextNumericBlock(byte[] data, uint rows)
        {
            var descriptor = new OriginOpjuRecordParser.ValueBlockItemDescriptor(
                OriginOpjuRecordParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
            var walk = typeof(OriginOpjuRecordParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<byte[], int, uint, OriginOpjuRecordParser.ValueBlockItemDescriptor, int, int>>();
            Assert.Equal(data.Length, walk(data, 3, rows, descriptor, 0));

            var block = new OriginOpjuRecordParser.ValueBlockRecord(0, data.Length, data, descriptor, rows);
            var decode = typeof(OriginOpjuRecordParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<OriginOpjuRecordParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
            var pool = ReadFixture("TwoWorksheets.opju").AsMemory(0x2D2, 0x40);
            return decode(block, pool);
        }

        // Isolate dataset decoding from the independently evolving window metadata reader.
        static OriginOpjuRecordParser ParseDatasetSection(byte[] data)
        {
            Assert.Equal(new byte[] { 0, 0, 0, 0, 0x0A }, data[0xE0..0xE5]);
            var parser = new OriginOpjuRecordParser();
            var read = typeof(OriginOpjuRecordParser).GetMethod("ReadDataColumnSection", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action<byte[], int>>(parser);
            read(data, 0xE5);
            return parser;
        }

        static byte[] ReadFixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDirectory, name));

        static string FixtureDirectory => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683");
    }
}
