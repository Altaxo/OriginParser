using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using ItemType = Altaxo.Serialization.Origin.OriginOpjuRecordParser.ValueBlockItemType;

namespace Altaxo.Serialization.Origin
{
    public class TestOriginOpjuRecordParser
    {
        [Fact]
        public void AllFilesCanBeParsedWithoutExceptions()
        {
            var dir = new DirectoryInfo(GetTestFilesDirectory());
            var files = dir.GetFiles("*.opju", SearchOption.AllDirectories);

            // Collects the failure of every file instead of stopping at the first one, so that one run shows all
            // fixture files that are not yet understood by the parser.
            var failures = new List<string>();

            foreach (var file in files)
            {
                try
                {
                    using var stream = file.OpenRead();
                    var parser = new OriginOpjuRecordParser();
                    parser.ParseIntoRecords(stream);
                    Assert.Equal("4.3683", parser.FormatVersion);
                }
                catch (Exception ex)
                {
                    failures.Add($"{file.FullName}: {ex.Message}");
                }
            }

            Assert.True(failures.Count == 0, string.Join(Environment.NewLine + Environment.NewLine, failures));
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

            var block = records.OfType<OriginOpjuRecordParser.ValueBlockRecord>().First();
            Assert.Equal(ItemType.Int32, block.Item.ItemType);
            Assert.Equal(4, block.Item.ElementWidth);
            Assert.Equal(39u, block.ItemCount);
            Assert.Equal(new byte[] { 0x0A, 0x05, 0x27, 0x4E, 0x00 }, block.Payload.ToArray());

            // The envelope directly in front of the block announces no length at all.
            var envelope = Assert.Single(records.OfType<OriginOpjuRecordParser.TLVRecord>(), r => r.NextOffset == block.Offset);
            Assert.Equal((byte)0x9B, envelope.Tag);
            Assert.Equal(0x18, envelope.Payload.Length);
            Assert.Equal(0x2222222222222222L, BitConverter.ToInt64(envelope.Payload.ToArray(), 8));
            Assert.Equal(envelope.NextOffset, block.Offset);

            // The block ends where the fixed region behind a block of that envelope tag begins.
            var behind = records.OfType<OriginOpjuRecordParser.UnknownRegionRecord>().First(r => r.Offset == block.NextOffset);
            Assert.Equal(new byte[] { 0x02, 0x01, 0x00, 0x0A }, behind.Payload.ToArray()[0..4]);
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

            var blocks = records.OfType<OriginOpjuRecordParser.ValueBlockRecord>().ToList();
            Assert.Equal(3, blocks.Count);
            Assert.Equal(new[] { ItemType.Int32, ItemType.Double, ItemType.Double }, blocks.Select(b => b.Item.ItemType));
            Assert.All(blocks, b => Assert.Equal(0x18, records.OfType<OriginOpjuRecordParser.TLVRecord>().First(r => r.NextOffset == b.Offset).Payload.Length));

            // Behind the last column the two byte run of its envelope is followed by the padding and the terminator.
            // Behind the terminator the window section starts, so more unknown regions may follow.
            var terminator = records.OfType<OriginOpjuRecordParser.UnknownRegionRecord>().First(r => r.Offset > blocks[^1].NextOffset);
            Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, terminator.Payload.ToArray());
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

            Assert.Empty(records.OfType<OriginOpjuRecordParser.ValueBlockRecord>());
            Assert.Empty(records.OfType<OriginOpjuRecordParser.WindowRecord>());

            var terminators = records.OfType<OriginOpjuRecordParser.UnknownRegionRecord>().Where(r => r.Payload.Length == 7).ToList();
            Assert.Equal(2, terminators.Count);
            Assert.All(terminators, t => Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, t.Payload.ToArray()));
            Assert.Equal(terminators[0].NextOffset, terminators[1].Offset);
        }

        /// <summary>
        /// The window section follows the data column section directly. Every window of the project is described by a
        /// record with tag 80 whose declared length is above the largest length of a plain record, whose payload starts
        /// with the name field &lt;length&gt; 00 00 &lt;name&gt; and whose run of child records ends in a trailing block
        /// that is closed by the record 8B (or 9B) 04 FF 7F 00 00.
        /// </summary>
        [Theory]
        [InlineData("OneWorksheet.opju", "Book1", 1)]
        [InlineData("OneWorksheetWithTwoSheets.opju", "Book1", 1)]
        [InlineData("OneWorksheetOneMatrix.opju", "Book1", 2)]
        [InlineData("Matrix2x3OfDifferentTypes.opju", "MDouble", 9)]
        [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet.opju", "Biro", 1)]
        [InlineData(@"SysVariations\NumberOfWindows\OneGraph.opju", "Valencia", 1)]
        [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet_OneMatrixOneWorksheet.opju", "Aachen", 3)]
        public void EveryWindowOfTheProjectIsDescribed(string file, string firstWindowName, int windowCount)
        {
            var records = ParseFixtureFile(file);
            var windows = records.OfType<OriginOpjuRecordParser.WindowRecord>().ToList();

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

                // The description closes with its closing record, and the long name of the window stands behind it.
                Assert.Equal(new byte[] { 0x04, 0xFF, 0x7F, 0x00, 0x00 }, window.Payload.Span[^5..].ToArray());
                Assert.True(window.Payload.Span[^6] is 0x8B or 0x9B);
            }

            var ordered = records.ToList();
            var indexOfFirstWindow = ordered.IndexOf(windows[0]);
            Assert.True(indexOfFirstWindow > 0);
            Assert.True(ordered[indexOfFirstWindow - 1].NextOffset <= windows[0].Offset);
        }

        /// <summary>
        /// The entry of a window ends with the preview image of that window: behind the description stand the long name
        /// and the storage entries of the window, and behind them stands the image the image table announces. A single
        /// 0x0A byte behind the image is followed by the description of the next window, and behind the image of the last
        /// window stands the terminator that closes the section. This fixture holds nine matrix windows.
        /// </summary>
        [Fact]
        public void WindowsAreSeparatedByTheirPreviewImages()
        {
            var data = ReadFixtureBytes("Matrix2x3OfDifferentTypes.opju");
            var records = ParseBytes(data);

            var windows = records.OfType<OriginOpjuRecordParser.WindowRecord>().ToList();
            var images = records.OfType<OriginOpjuRecordParser.PngRecord>().ToList();

            Assert.Equal(new[] { "MDouble", "MReal", "MShort", "MLong", "MChar", "MByte", "MUShort", "MULong", "MComplex" }, windows.Select(w => w.Name));
            Assert.Equal(windows.Count, images.Count);

            for (int i = 0; i < windows.Count; ++i)
            {
                // The image of a window stands behind the description of that window, and a single 0x0A byte closes it.
                Assert.True(images[i].Offset >= windows[i].NextOffset);
                Assert.Equal((byte)0x0A, data[images[i].NextOffset]);

                if (i + 1 < windows.Count)
                    Assert.Equal(images[i].NextOffset + 1, windows[i + 1].Offset);
                else
                    Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, data.AsSpan(images[i].NextOffset + 1, 7).ToArray());
            }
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

            Assert.Empty(records.OfType<OriginOpjuRecordParser.WindowRecord>());

            var terminators = records.OfType<OriginOpjuRecordParser.UnknownRegionRecord>().Where(r => r.Payload.ToArray().AsSpan().SequenceEqual(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 })).ToList();
            Assert.Equal(2, terminators.Count);
            Assert.Equal(terminators[0].NextOffset, terminators[1].Offset);
        }

        /// <summary>
        /// Every file of the fixture corpus either starts its window section with a window description or leaves the
        /// section empty. Every description is closed by the preview image of its window, and the images of the image
        /// table follow the order of the descriptions: the image with index k stands behind the description with index k
        /// and in front of the description with index k+1. Behind the image of the last window stands the terminator of
        /// the section.
        /// </summary>
        [Fact]
        public void EveryWindowDescriptionIsClosedByItsPreviewImage()
        {
            var dir = new DirectoryInfo(GetTestFilesDirectory());

            foreach (var file in dir.GetFiles("*.opju", SearchOption.AllDirectories))
            {
                var data = File.ReadAllBytes(file.FullName);
                using var stream = file.OpenRead();
                var records = new OriginOpjuRecordParser().ParseIntoRecords(stream);

                var windows = records.OfType<OriginOpjuRecordParser.WindowRecord>().ToList();
                var images = records.OfType<OriginOpjuRecordParser.PngRecord>().ToList();

                // A described window has exactly one preview image, and a project without described windows has none.
                Assert.Equal(images.Count, windows.Count);
                if (windows.Count == 0)
                    continue;

                Assert.All(windows, window =>
                {
                    Assert.Equal(0x80, window.Tag);
                    Assert.NotEmpty(window.Name);
                    Assert.All(window.Name, nameByte => Assert.True(nameByte >= ' ' && nameByte <= '~'));
                    Assert.True(window.Children.Count >= 4, file.Name + ": the window description holds too few child records.");
                });

                for (int i = 0; i < windows.Count; ++i)
                {
                    Assert.True(images[i].Offset >= windows[i].NextOffset, file.Name + ": the preview image does not stand behind the window description.");
                    Assert.Equal((byte)0x0A, data[images[i].NextOffset]);

                    if (i + 1 < windows.Count)
                        Assert.Equal(images[i].NextOffset + 1, windows[i + 1].Offset);
                    else
                        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 }, data.AsSpan(images[i].NextOffset + 1, 7).ToArray());
                }
            }
        }

        /// <summary>
        /// A window description is longer than any plain record, which is what tells the two apart at the beginning of the
        /// window section. A record with the length of a plain record at that place is rejected.
        /// </summary>
        [Fact]
        public void WindowDescriptionWithTheLengthOfAPlainRecordIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var window = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.WindowRecord>());

            data[window.Offset + 1] = 0x60;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("invalid declared length", ex.Message);
        }

        /// <summary>
        /// Every window description of the fixture corpus closes with the record 8B (or 9B) 04 FF 7F 00 00, so a description
        /// whose closing record is broken is rejected rather than trusted.
        /// </summary>
        [Fact]
        public void WindowDescriptionThatDoesNotCloseWithItsClosingRecordIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var window = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.WindowRecord>());

            data[window.NextOffset - 6] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("does not close with the record", ex.Message);
        }

        /// <summary>
        /// The payload of a window description starts with the name field &lt;length&gt; 00 00 &lt;name&gt;. Without the two
        /// zero bytes behind the length of that field the record is not a window description.
        /// </summary>
        [Fact]
        public void WindowDescriptionWithoutNameFieldIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var window = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.WindowRecord>());

            data[window.Offset + 3] = 0x01;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("does not start with the name field", ex.Message);
        }

        /// <summary>
        /// The preview image that closes a window description is announced by the image table: an image table with fewer
        /// images than the project has window descriptions leaves a window description unclosed and is rejected.
        /// </summary>
        [Fact]
        public void WindowDescriptionWithoutPreviewImageIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheetOneMatrix.opju");
            var table = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.ImageTableRecord>());

            // The table announces two images; announcing one image leaves the second window description unclosed.
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(table.Offset, 4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(table.Offset + 12, 4), 16);

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("not closed by a preview image", ex.Message);
        }

        /// <summary>
        /// A single 0x0A byte behind the preview image of a window closes the image and separates it from the next window
        /// description, so a preview image that is not closed that way is rejected.
        /// </summary>
        [Fact]
        public void PreviewImageThatIsNotClosedByItsEndMarkerIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var image = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.PngRecord>());

            data[image.NextOffset] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("is not closed by 0x0A", ex.Message);
        }

        /// <summary>
        /// The window section is closed by the same terminator that closes the data column section, so a project whose
        /// window section is not terminated is rejected.
        /// </summary>
        [Fact]
        public void WindowSectionWithoutTerminatorIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var image = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.PngRecord>());

            // Behind the 0x0A that closes the image stands the terminator of the window section; breaking its 0x0A byte
            // leaves the section open.
            data[image.NextOffset + 1 + 5] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("terminator of the window section", ex.Message);
        }

        /// <summary>
        /// The values of a literal run are stored with a width dependent encoding: one byte for an element width of 1, two
        /// bytes little endian for an element width of 2, and a variable length integer for an element width of 4. The run
        /// control value 0B of these columns announces six literal values, and the item count 06 bounds the block although
        /// the envelope announces no byte count for integer columns.
        /// </summary>
        [Fact]
        public void IntegerValuesOfALiteralRunAreStoredWidthDependent()
        {
            var records = ParseFixtureFile("Matrix2x3OfDifferentTypes.opju");
            var blocks = records.OfType<OriginOpjuRecordParser.ValueBlockRecord>().ToDictionary(b => b.Item.ItemType);

            Assert.Equal(new byte[] { 0x0A, 0x05, 0x06, 0x0B, 0x0B, 0x00, 0x0C, 0x00, 0x15, 0x00, 0x16, 0x00, 0x1F, 0x00, 0x20, 0x00 }, blocks[ItemType.Int16].Payload.ToArray());
            Assert.Equal(new byte[] { 0x0A, 0x05, 0x06, 0x0B, 0x16, 0x18, 0x2A, 0x2C, 0x3E, 0x40 }, blocks[ItemType.Int32].Payload.ToArray());
            Assert.Equal(new byte[] { 0x0A, 0x05, 0x06, 0x0B, 0x0B, 0x0C, 0x15, 0x16, 0x1F, 0x20 }, blocks[ItemType.SByte].Payload.ToArray());
            Assert.All(blocks.Values, b => Assert.Equal(6u, b.ItemCount));
        }

        /// <summary>
        /// The single value of a run of equal values uses the same width dependent encoding as the values of a literal run.
        /// The missing value of a column is stored as all bits set: as the two bytes FF FF in a 16 bit column, and as the
        /// five bytes FF FF FF FF 0F in a 32 bit column - which is a variable length integer, not four raw bytes.
        /// </summary>
        [Fact]
        public void MissingIntegerValuesAreStoredWidthDependent()
        {
            var records = ParseFixtureFile("WksDifferentNumericColumns.opju");
            var blocks = records.OfType<OriginOpjuRecordParser.ValueBlockRecord>().ToDictionary(b => b.Item.ItemType);

            // Run control 0D announces seven literal values, the second of them the missing value FF FF, and run control
            // 2E announces 23 equal values stored once as 00 00: 30 items in total.
            Assert.Equal(new byte[] { 0x0A, 0x05, 0x1E, 0x0D, 0x01, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2E, 0x00, 0x00 }, blocks[ItemType.UInt16].Payload.ToArray());

            // The missing value of the 32 bit column is the variable length integer FF FF FF FF 0F.
            Assert.Equal(new byte[] { 0x0A, 0x05, 0x1E, 0x0D, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0x0F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2E, 0x00 }, blocks[ItemType.UInt32].Payload.ToArray());

            Assert.Equal(30u, blocks[ItemType.UInt16].ItemCount);
            Assert.Equal(30u, blocks[ItemType.UInt32].ItemCount);
        }

        /// <summary>
        /// The preview record points to the image table with an absolute offset. The table announces the number of images
        /// and the byte count of its entries, which is always 16 bytes per entry, and every entry frames a complete PNG
        /// image stored elsewhere in the file. The entries need not stand in file order, but the images are reported in
        /// ascending offset order and their table stands behind all of them.
        /// </summary>
        [Theory]
        [InlineData("OneWorksheet.opju", 1)]
        [InlineData("OneWorksheetOneMatrix.opju", 2)]
        [InlineData("TwoWorksheets.opju", 2)]
        [InlineData("WksThreeGroups.opju", 4)]
        [InlineData("Matrix2x3OfDifferentTypes.opju", 9)]
        public void ImageTableListsEveryEmbeddedPng(string file, int imageCount)
        {
            var records = ParseFixtureFile(file);

            var table = Assert.Single(records.OfType<OriginOpjuRecordParser.ImageTableRecord>());
            Assert.Equal(imageCount, table.ImageCount);
            Assert.Equal(16 + 16 * imageCount, table.Length);

            // The header announces the number of entries and their byte count; the four bytes in between hold zero.
            Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00 }, table.Payload.Span.Slice(8, 4).ToArray());
            Assert.Equal(16 * imageCount, BitConverter.ToInt32(table.Payload.Span.Slice(12, 4)));

            var pngs = records.OfType<OriginOpjuRecordParser.PngRecord>().ToList();
            Assert.Equal(imageCount, pngs.Count);
            Assert.All(pngs, png =>
            {
                Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Payload.Span[..8].ToArray());
                Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 }, png.Payload.Span[^12..].ToArray());
            });

            // Every entry of the table names one of the images, and the images never overlap.
            var entries = Enumerable.Range(0, imageCount)
                .Select(i => (Offset: BitConverter.ToInt64(table.Payload.Span.Slice(16 + 16 * i, 8)), Length: BitConverter.ToInt64(table.Payload.Span.Slice(16 + 16 * i + 8, 8))))
                .ToList();
            Assert.Equal(entries.Select(e => e.Offset).OrderBy(o => o), pngs.Select(p => (long)p.Offset));
            Assert.Equal(entries.Sum(e => e.Length), pngs.Sum(p => (long)p.Length));
            Assert.True(pngs.Zip(pngs.Skip(1)).All(pair => pair.First.NextOffset <= pair.Second.Offset));
            Assert.True(table.Offset >= pngs[^1].NextOffset);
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

            var pointer = Assert.Single(records.OfType<OriginOpjuRecordParser.ImageTableOffsetRecord>());
            Assert.Equal(new byte[8], pointer.Payload.ToArray());
            Assert.Empty(records.OfType<OriginOpjuRecordParser.ImageTableRecord>());
            Assert.Empty(records.OfType<OriginOpjuRecordParser.PngRecord>());
        }

        /// <summary>
        /// The images of the project are inserted into the record list by the window section, one behind the description
        /// of the window they belong to. Their table is found by the pointer of the preview record instead of by reading
        /// the sequential stream, so it is appended behind the records of that stream; in every file of the fixture corpus
        /// it stands behind the images it lists, so the record list stays in ascending offset order.
        /// </summary>
        [Fact]
        public void ImageTableStandsBehindTheRecordsOfTheSequentialStream()
        {
            var dir = new DirectoryInfo(GetTestFilesDirectory());

            foreach (var file in dir.GetFiles("*.opju", SearchOption.AllDirectories))
            {
                using var stream = file.OpenRead();
                var parser = new OriginOpjuRecordParser();
                var records = parser.ParseIntoRecords(stream);

                Assert.True(records.Zip(records.Skip(1)).All(pair => pair.First.Offset < pair.Second.Offset), file.Name + ": the records are not in ascending offset order.");

                var table = records.OfType<OriginOpjuRecordParser.ImageTableRecord>().SingleOrDefault();
                var pngs = records.OfType<OriginOpjuRecordParser.PngRecord>().ToList();
                if (table is null)
                {
                    Assert.Empty(pngs);
                    continue;
                }

                Assert.Equal(table.ImageCount, pngs.Count);
                Assert.True(table.Offset >= pngs[^1].NextOffset, file.Name + ": the image table does not stand behind its images.");
            }
        }

        /// <summary>
        /// The four bytes between the image count and the byte count of the entries hold zero in every file of the fixture
        /// corpus, so a project whose image table announces anything else is rejected rather than trusted.
        /// </summary>
        [Fact]
        public void ImageTableWithNonZeroReservedBytesIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var table = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.ImageTableRecord>());

            data[table.Offset + 8] = 0x01;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("reserved", ex.Message);
        }

        /// <summary>
        /// An entry of the image table has to frame a complete PNG image. Breaking the signature of the stored image
        /// therefore invalidates the whole table.
        /// </summary>
        [Fact]
        public void ImageTableEntryThatDoesNotFrameAPngIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var image = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.PngRecord>());

            data[image.Offset] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("does not frame a PNG image", ex.Message);
        }

        /// <summary>
        /// The entries of the image table need not stand in file order, but two entries that name overlapping byte runs
        /// are ambiguous and are rejected.
        /// </summary>
        [Fact]
        public void OverlappingImageTableEntriesAreRejected()
        {
            var data = ReadFixtureBytes("OneWorksheetOneMatrix.opju");
            var records = ParseBytes(data);
            var table = Assert.Single(records.OfType<OriginOpjuRecordParser.ImageTableRecord>());
            var images = records.OfType<OriginOpjuRecordParser.PngRecord>().ToList();
            Assert.Equal(2, images.Count);

            // The second entry is pointed at the first image, so both entries name the same byte run.
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(table.Offset + 16 + 16, 8), images[0].Offset);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(table.Offset + 16 + 16 + 8, 8), images[0].Length);

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("overlap", ex.Message);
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
            var notes = records.OfType<OriginOpjuRecordParser.NoteRecord>().ToList();

            Assert.Equal(expectedNames.Split(','), notes.Select(n => n.Name));
            Assert.All(notes, note => Assert.True(note.NextOffset <= records.First(r => r is OriginOpjuRecordParser.ResultsLogRecord).Offset, file + ": a notes entry stands behind the entry of the results log."));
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
            var note = Assert.Single(records.OfType<OriginOpjuRecordParser.NoteRecord>());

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
        /// Behind the notes entries stands the entry of the project in the results log, closed by the terminator of the
        /// section and followed by the project tree. Every project of the fixture corpus holds exactly one entry in the
        /// results log with the name ResultsLog and an empty text, and exactly one project tree. The byte count of the tree
        /// announces exactly the byte run up to the image table of the project: in every one of the 212 projects of the
        /// SysVariations folder that holds an image table, the tree ends where the table starts.
        /// </summary>
        [Fact]
        public void EveryProjectHoldsOneResultsLogEntryAndOneProjectTree()
        {
            var dir = new DirectoryInfo(GetTestFilesDirectory());
            var files = dir.GetFiles("*.opju", SearchOption.AllDirectories);

            foreach (var file in files)
            {
                using var stream = file.OpenRead();
                var records = new OriginOpjuRecordParser().ParseIntoRecords(stream).ToList();

                var resultsLog = Assert.Single(records.OfType<OriginOpjuRecordParser.ResultsLogRecord>());
                Assert.Equal("ResultsLog", resultsLog.Name);
                Assert.Equal(string.Empty, resultsLog.Text);

                var terminator = Assert.Single(records.OfType<OriginOpjuRecordParser.NoteSectionTerminatorRecord>());
                Assert.Equal(resultsLog.NextOffset, terminator.Offset);

                var tree = Assert.Single(records.OfType<OriginOpjuRecordParser.ProjectTreeRecord>());
                Assert.Equal(terminator.NextOffset, tree.Offset);
                Assert.True(tree.NextOffset <= file.Length, file.Name + ": the project tree reaches behind the end of the file.");

                // The byte count of the tree counts one byte more than the run behind it, like the length byte of a
                // parent record, and it ends where the image table of the project starts.
                Assert.Equal(tree.DeclaredLength + 1, tree.Length);

                var table = records.OfType<OriginOpjuRecordParser.ImageTableRecord>().SingleOrDefault();
                if (table is not null)
                    Assert.Equal(table.Offset, tree.NextOffset);
            }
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
            var tree = Assert.Single(records.OfType<OriginOpjuRecordParser.ProjectTreeRecord>());

            Assert.Equal(new byte[] { 0x0A, 0x80, 0x06, 0x04, 0xDE, 0x36, 0x10, 0x03, 0x89 }, tree.Payload.Span[4..13].ToArray());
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
            var note = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.NoteRecord>());

            // The declared length of the description is stored in a single byte behind its tag, and the tag byte of the
            // name record is the last byte it counts.
            data[note.Offset + 1 + data[note.Offset + 1]] = 0x80;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("name record", ex.Message);
        }

        /// <summary>
        /// The entry of the results log is the last entry of the section, and it is the only entry whose name is
        /// ResultsLog. An entry with another name is not the entry of the results log, so the section is not closed.
        /// </summary>
        [Fact]
        public void SectionWithoutResultsLogEntryIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var resultsLog = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.ResultsLogRecord>());

            // The name of the entry stands directly behind the payload of its description, which is framed by a single
            // length byte.
            data[resultsLog.Offset + 2 + data[resultsLog.Offset + 1]] = (byte)'X';

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("results log", ex.Message);
        }

        /// <summary>
        /// The six zero bytes and the 0A byte that close the note and folder section are what tells the end of the section
        /// apart from the description of another notes window, so a broken terminator leaves the section unterminated.
        /// </summary>
        [Fact]
        public void NoteSectionWithoutTerminatorIsRejected()
        {
            var data = ReadFixtureBytes(Path.Combine("SysVariations", "NumberOfWindows", "TwoNotes.opju"));
            var terminator = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.NoteSectionTerminatorRecord>());

            data[terminator.Offset + 6] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("terminator of the note and folder section", ex.Message);
        }

        /// <summary>
        /// The byte count of the project tree is only trustworthy together with the marker that introduces the block,
        /// because the count is the only framing of the block.
        /// </summary>
        [Fact]
        public void ProjectTreeWithoutMarkerIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var tree = Assert.Single(ParseBytes(data).OfType<OriginOpjuRecordParser.ProjectTreeRecord>());

            data[tree.Offset + 5] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("marker of the project tree", ex.Message);
        }

        /// <summary>
        /// A worksheet dataset is named book_column, so the two datasets Book1_A and Book1_B of this fixture become the
        /// columns A and B of sheet 1 of the book Book1. The index of a column is the position it was read at.
        /// </summary>
        [Fact]
        public void WorksheetDatasetsBecomeColumnsOfABook()
        {
            var parser = ParseFixture("OneWorksheet.opju");

            var book = Assert.Single(parser.Books);
            Assert.Equal("Book1", book.Name);

            var sheet = Assert.Single(book.Sheets);
            Assert.Equal(1, sheet.Number);
            Assert.Equal(new[] { "A", "B" }, sheet.Columns.Select(c => c.Name));
            Assert.Equal(new[] { "Book1_A", "Book1_B" }, sheet.Columns.Select(c => c.DatasetName));
            Assert.Equal(new[] { 0, 1 }, sheet.Columns.Select(c => c.Index));
            Assert.Equal(new[] { 1, 2 }, sheet.Columns.Select(c => c.ColIndex));
            Assert.All(sheet.Columns, c => Assert.Equal(0, c.Sheet));

            // The number of rows of a column is the number of items of its value block, which is the only count the
            // dataset announces for the column.
            var valueBlocks = ParseFixtureFile("OneWorksheet.opju").OfType<OriginOpjuRecordParser.ValueBlockRecord>().ToList();
            Assert.Equal(valueBlocks.Select(b => (int)b.ItemCount), sheet.Columns.Select(c => c.NumRows));
        }

        /// <summary>
        /// The number behind the at sign of a dataset name selects the sheet of the book, so the datasets Book1_A@2 and
        /// Book1_B@2 are put into the second sheet while Book1_A and Book1_B stay in the first one.
        /// </summary>
        [Fact]
        public void DatasetNameSuffixSelectsTheSheetOfTheBook()
        {
            var parser = ParseFixture("OneWorksheetWithTwoSheets.opju");

            var book = Assert.Single(parser.Books);
            Assert.Equal(new[] { 1, 2 }, book.Sheets.Select(s => s.Number));
            Assert.All(book.Sheets, s => Assert.Equal(new[] { "A", "B" }, s.Columns.Select(c => c.Name)));
            Assert.Equal(new[] { "Book1_A", "Book1_B", "Book1_A@2", "Book1_B@2" }, book.Sheets.SelectMany(s => s.Columns).Select(c => c.DatasetName));
            // The sheet index of a column is zero-based, the sheet number in its dataset name is one-based.
            Assert.Equal(new[] { 0, 0, 1, 1 }, book.Sheets.SelectMany(s => s.Columns).Select(c => c.Sheet));

            // Every sheet numbers its own columns from the left, so the columns of the second sheet start at 0 again.
            Assert.Equal(new[] { 0, 1, 0, 1 }, book.Sheets.SelectMany(s => s.Columns).Select(c => c.Index));
        }

        /// <summary>
        /// The part in front of the underscore is the name of the book, so the datasets of Book1 and Book2 build two
        /// books of the DOM, in the order in which their first dataset occurs in the file.
        /// </summary>
        [Fact]
        public void DatasetsOfDifferentBooksBecomeSeparateBooks()
        {
            var parser = ParseFixture("TwoWorksheets.opju");

            Assert.Equal(new[] { "Book1", "Book2" }, parser.Books.Select(b => b.Name));
            Assert.All(parser.Books, book =>
            {
                var sheet = Assert.Single(book.Sheets);
                Assert.Equal(new[] { "A", "B" }, sheet.Columns.Select(c => c.Name));
            });
        }

        /// <summary>
        /// A dataset whose descriptor announces 0x50 or 0x51 instead of 0x10 holds the cells of a matrix sheet, and its
        /// name is the name of the matrix window instead of the name of a book and a column.
        /// </summary>
        [Fact]
        public void MatrixDatasetsBecomeMatrixWindows()
        {
            var parser = ParseFixture("Matrix2x3OfDifferentTypes.opju");

            Assert.Empty(parser.Books);
            Assert.Equal(new[] { "MDouble", "MReal", "MShort", "MLong", "MChar", "MByte", "MUShort", "MULong", "MComplex" },
                parser.Matrices.Select(m => m.Name));

            Assert.All(parser.Matrices, matrix =>
            {
                var sheet = Assert.Single(matrix.Sheets);
                Assert.Equal(0, sheet.Index);

                var dataset = Assert.Single(matrix.Datasets);
                Assert.Equal(matrix.Name, dataset.DatasetName);
                Assert.Equal(string.Empty, dataset.Name);
            });
        }

        /// <summary>
        /// A project can hold worksheet and matrix datasets at the same time; the descriptor decides which dataset belongs
        /// to the book and which one to the matrix.
        /// </summary>
        [Fact]
        public void WorksheetAndMatrixDatasetsAreSeparated()
        {
            var parser = ParseFixture("OneWorksheetOneMatrix.opju");

            var book = Assert.Single(parser.Books);
            Assert.Equal(new[] { "A", "B", "C" }, book.Sheets[0].Columns.Select(c => c.Name));

            var matrix = Assert.Single(parser.Matrices);
            Assert.Equal("MBook1", matrix.Name);
            Assert.Equal("MBook1", Assert.Single(matrix.Datasets).DatasetName);
        }

        /// <summary>
        /// The second byte of the dataset descriptor announces the kind of the dataset, and nothing else in the dataset
        /// does. A value that is neither 0x10 nor 0x50 or 0x51 leaves the kind of the dataset undecided.
        /// </summary>
        [Fact]
        public void DatasetWithUnknownKindIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var descriptor = ParseBytes(data).OfType<OriginOpjuRecordParser.ParentRecord>()
                .SelectMany(parent => parent.Children)
                .OfType<OriginOpjuRecordParser.TLVRecord>()
                .First(record => record.Payload.Length == 4 && record.Payload.Span[0] == 0xCA && record.Payload.Span[1] == 0x10);

            data[descriptor.Offset + 3] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("unknown dataset kind", ex.Message);
        }

        /// <summary>
        /// The name of a dataset is the only clue to the book, the column and the sheet it belongs to, so a name that is
        /// not printable text cannot be used and is rejected.
        /// </summary>
        [Fact]
        public void DatasetNameWithControlCharacterIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var nameRecord = ParseBytes(data).OfType<OriginOpjuRecordParser.ParentRecord>()
                .SelectMany(parent => parent.Children)
                .OfType<OriginOpjuRecordParser.TLVRecord>()
                .First(record => record.Text == "Book1_A");

            data[nameRecord.Offset + 2] = 0x01;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("control character", ex.Message);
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
        /// A worksheet without a single column announces itself only by its window description, so the description adds the
        /// empty book to the DOM; the marker of its application names a worksheet, and no dataset contradicts it.
        /// </summary>
        [Fact]
        public void WorksheetWithoutColumnsBecomesEmptyBook()
        {
            var parser = ParseFixture(Path.Combine("SysVariations", "NumberOfWindows", "OneEmptyWorksheet.opju"));

            var book = Assert.Single(parser.Books);
            Assert.Equal("Biro", book.Name);
            Assert.Empty(book.Sheets);
            Assert.NotEqual(default, book.CreationDate);
            Assert.Empty(parser.Graphs);
            Assert.Empty(parser.Matrices);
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
        /// The description of a matrix window names the matrix that its datasets already announced, and the marker of the
        /// application confirms that the window is a matrix instead of a worksheet.
        /// </summary>
        [Fact]
        public void MatrixWindowKeepsTheMatrixOfTheDatasets()
        {
            var parser = ParseFixture("Matrix137x179.opju");

            var matrix = Assert.Single(parser.Matrices);
            Assert.Equal("MBook1", matrix.Name);
            Assert.Single(matrix.Datasets);
            Assert.NotEqual(default, matrix.CreationDate);
            Assert.Empty(parser.Graphs);
        }

        /// <summary>
        /// One project can hold a matrix window and two windows of worksheets without columns; the markers of the
        /// applications tell them apart, and only the matrix holds datasets.
        /// </summary>
        [Fact]
        public void EveryWindowOfTheProjectBecomesAnObjectOfTheDOM()
        {
            var parser = ParseFixture(Path.Combine("SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneMatrixOneWorksheet.opju"));

            Assert.Equal(new[] { "Mira", "Biro" }, parser.Books.Select(b => b.Name));
            Assert.All(parser.Books, book => Assert.Empty(book.Sheets));

            var matrix = Assert.Single(parser.Matrices);
            Assert.Equal("Aachen", matrix.Name);
            Assert.Single(matrix.Datasets);
        }

        /// <summary>
        /// The description of the window <c>Book1</c> of this fixture ends before its dates record, because the run of
        /// child records stops where a plain record no longer fits into the description. No date can be read there, and
        /// that is not an error.
        /// </summary>
        [Fact]
        public void WindowWithoutDatesRecordKeepsNoDate()
        {
            var parser = ParseFixture("OneWorksheetWithTwoSheets.opju");

            var book = Assert.Single(parser.Books);
            Assert.Equal("Book1", book.Name);
            Assert.Equal(default, book.CreationDate);
            Assert.Equal(default, book.ModificationDate);
        }

        /// <summary>
        /// The application marker is the only place inside a window description that announces the kind of the window, so
        /// a description without it leaves the kind undecided.
        /// </summary>
        [Fact]
        public void WindowWithoutApplicationMarkerIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var marker = FindApplicationMarker(data);

            // The name of the application stands at the end of the payload of the marker.
            data[marker.Offset + 2 + 7] = 0x58;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("application marker", ex.Message);
        }

        /// <summary>
        /// The marker of a worksheet announces the kind of the window in the bytes in front of the application name, and
        /// only the two byte pairs of the corpus are known for these bytes.
        /// </summary>
        [Fact]
        public void WindowWithUnknownApplicationMarkerShapeIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var marker = FindApplicationMarker(data);

            data[marker.Offset + 2] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("unknown shape", ex.Message);
        }

        /// <summary>
        /// The dates of a window are two little-endian Julian day numbers, so a value that is no Julian day number of a
        /// plausible date is reported instead of being turned into a meaningless timestamp.
        /// </summary>
        [Fact]
        public void WindowWithImplausibleDateIsRejected()
        {
            var data = ReadFixtureBytes("OneWorksheet.opju");
            var dates = ParseBytes(data).OfType<OriginOpjuRecordParser.WindowRecord>()
                .SelectMany(window => window.Children)
                .First(record => record is OriginOpjuRecordParser.TLVRecord tlv && tlv.Tag == 0x86 && tlv.Payload.Length == 0x10);

            // The highest byte of the little-endian double of the creation date.
            data[dates.Offset + 2 + 7] = 0x00;

            var ex = Assert.Throws<InvalidDataException>(() => ParseBytes(data));
            Assert.Contains("Julian day", ex.Message);
        }

        /// <summary>Returns the child record of a window description that names the application which wrote the project.</summary>
        static OriginOpjuRecordParser.TLVRecord FindApplicationMarker(byte[] data)
        {
            var applicationName = new byte[] { 0x4F, 0x52, 0x49, 0x47, 0x49, 0x4E };

            return (OriginOpjuRecordParser.TLVRecord)ParseBytes(data).OfType<OriginOpjuRecordParser.WindowRecord>()
                .SelectMany(window => window.Children)
                .First(record => record is OriginOpjuRecordParser.TLVRecord tlv && tlv.Payload.Length >= applicationName.Length &&
                    tlv.Payload.Span[^applicationName.Length..].SequenceEqual(applicationName));
        }

        /// <summary>Parses a fixture file and returns the parser, so that a test can inspect the DOM it built.</summary>
        static OriginOpjuRecordParser ParseFixture(string relativePath)
        {
            var file = Path.Combine(GetTestFilesDirectory(), relativePath);
            using var stream = File.OpenRead(file);
            var parser = new OriginOpjuRecordParser();
            parser.ParseIntoRecords(stream);
            Assert.Equal("4.3683", parser.FormatVersion);
            return parser;
        }

        static IReadOnlyList<OriginOpjuRecordParser.IRecord> ParseFixtureFile(string relativePath)
        {
            var file = Path.Combine(GetTestFilesDirectory(), relativePath);
            using var stream = File.OpenRead(file);
            var parser = new OriginOpjuRecordParser();
            var records = parser.ParseIntoRecords(stream);
            Assert.Equal("4.3683", parser.FormatVersion);
            return records;
        }

        /// <summary>Reads the bytes of a fixture file so that a test can corrupt them before parsing.</summary>
        static byte[] ReadFixtureBytes(string relativePath) => File.ReadAllBytes(Path.Combine(GetTestFilesDirectory(), relativePath));

        /// <summary>Parses project bytes that a test modified.</summary>
        static IReadOnlyList<OriginOpjuRecordParser.IRecord> ParseBytes(byte[] data)
        {
            using var stream = new MemoryStream(data);
            return new OriginOpjuRecordParser().ParseIntoRecords(stream);
        }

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
    }
}
