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
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;

namespace Altaxo.Serialization.Origin.Opju
{
    /// <summary>
    /// New attempt to create a record parser for OPJU files.
    /// The new attempt is to create a parser that reads straightforwardly without resynchronization.
    /// </summary>
    public partial class OriginOpjuParser
    {
        /// <summary>The ASCII marker that introduces the preview image table pointer.</summary>
        private static ReadOnlySpan<byte> PreviewMarker => "PrvwOPJU"u8;

        /// <summary>
        /// The maximum payload length accepted for a plain candidate record while scanning an unstructured region.
        /// Child records with a proven parent boundary may use the full byte-sized length.
        /// </summary>
        private const int MaxTLVLength = 0x60;



        /// <summary>
        /// The value the envelope of a value block holds instead of the byte count of its value block.
        /// </summary>
        /// <remarks>
        /// When the envelope carries this filler, the end of the value block has to be derived from the type and the
        /// number of the items stored in it, see <see cref="WalkValueBlockItems"/>.
        /// </remarks>
        private const long UndeclaredValueBlockLength = 0x2222222222222222L;

        /// <summary>
        /// The bytes that close the data column section.
        /// </summary>
        /// <remarks>
        /// The section holds one entry per data column of the project. Behind the last entry, and directly in front of
        /// the window descriptions, stand these seven bytes; a project without any data column holds them alone. Since
        /// a record tag is never zero, the zero byte that introduces them is what distinguishes the end of the section
        /// from the parent record of the next data column.
        /// </remarks>
        private static ReadOnlySpan<byte> DataColumnSectionTerminator => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 };

        /// <summary>The bytes that introduce a PNG image.</summary>
        private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>The IEND chunk that closes a PNG image: its length field, its type and its CRC.</summary>
        private static ReadOnlySpan<byte> PngEnd => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

        /// <summary>
        /// The bytes that close the note and folder section.
        /// </summary>
        /// <remarks>
        /// The section holds one entry per notes window of the project and, as its last entry, the entry of the project in
        /// the results log. Behind that entry, and directly in front of the project tree, stand these eight bytes. Since a
        /// record tag is never zero, the zero byte that introduces them is what distinguishes the end of the section from
        /// the description of the next notes window. In contrast to the terminator of the data column section, which is
        /// closed by a single <c>0A</c> byte, six zero bytes stand in front of the <c>0A</c> byte here.
        /// </remarks>
        private static ReadOnlySpan<byte> NoteSectionTerminator => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 };

        /// <summary>The bytes that introduce the project tree behind its byte count.</summary>
        private static ReadOnlySpan<byte> ProjectTreeMarker => new byte[] { 0x80, 0x06, 0x04, 0xDE, 0x36, 0x10, 0x03, 0x89 };

        /// <summary>
        /// The length of the block that closes a notes entry behind the text of the notes window.
        /// </summary>
        /// <remarks>
        /// The block carries no byte count of its own. In the 5 notes entries of the fixture corpus it holds always the
        /// same 63 bytes, which start with <c>3D</c> and are closed by <c>00 0A</c>, so the block is framed by this length
        /// and by its first and last bytes.
        /// </remarks>
        private const int NoteEntryBlockLength = 63;

        private byte[] _fileData;
        private List<IRecord> _records = new List<IRecord>();

        public IList<IRecord> Records => _records;

        /// <summary>The offset of the first byte of the body, i.e. the byte directly behind the header line.</summary>
        private int _bodyStart;

        /// <summary>Gets the format version from the file header.</summary>
        public string FormatVersion { get; private set; }


        public OriginOpjuParser()
        {

        }

        public OriginOpjuParser(Stream originFile)
        {
            ParseIntoRecords(originFile);
        }

        public IReadOnlyList<IRecord> ParseIntoRecords(FileInfo file)
        {
            byte[] data;
            using (var originFile = file.OpenRead())
            {
                // Read records data into memory.
                data = new byte[originFile.Length];
                originFile.ReadExactly(data, 0, data.Length);
            }
            return ParseIntoRecords(data);
        }

        /// <summary>Reads the project header and partitions the body into records, indexed PNG images and unknown regions.</summary>
        /// <param name="originFile">The stream containing the project bytes.</param>
        /// <returns>The body records in file order. The child records of a parent record are held by that record.</returns>
        /// <remarks>
        /// Record recognition and resynchronization are heuristic; unknown regions are scanner gaps, not necessarily
        /// native format blocks. The value block is the exception: its length is stated by its envelope, so it becomes
        /// a record with a proven boundary.
        /// </remarks>
        public IReadOnlyList<IRecord> ParseIntoRecords(Stream originFile)
        {
            // Read records data into memory.
            var data = new byte[originFile.Length];
            originFile.ReadExactly(data, 0, data.Length);
            return ParseIntoRecords(data);
        }


        /// <summary>Reads the project header and partitions the body into records, indexed PNG images and unknown regions.</summary>
        /// <param name="originFile">The stream containing the project bytes.</param>
        /// <returns>The body records in file order. The child records of a parent record are held by that record.</returns>
        /// <remarks>
        /// Record recognition and resynchronization are heuristic; unknown regions are scanner gaps, not necessarily
        /// native format blocks. The value block is the exception: its length is stated by its envelope, so it becomes
        /// a record with a proven boundary.
        /// </remarks>
        public IReadOnlyList<IRecord> ParseIntoRecords(byte[] data)
        {

            _fileData = data;

            ReadProjectHeader(data);

            do
            {
                ReadTLVRecord(data, _records[^1].NextOffset);
            } while (!IsPreviewTLVRecord(_records[^1]));

            // read the image table offset
            var imageTableOffset = BitConverter.ToInt64(data, _records[^1].NextOffset - 2);
            _records.Add(new ImageTableOffsetRecord(_records[^1].NextOffset - 2, 8, new ReadOnlyMemory<byte>(data, _records[^1].NextOffset - 2, 8)));

            // The image table is not part of the sequential record stream: the preview record points to it with an
            // absolute offset. The images it lists do stand inside the sequential stream, one behind every window
            // description, so they are read here and inserted by ReadWindowSection at their place in that stream.
            var (previewImages, imageTableRecord) = ReadImageTable(data, imageTableOffset);

            // the next record is an Int32-length record, which is the project windows description (size and position of the main window, the size of the project file etc.).
            ReadInt32LengthRecord(data, _records[^1].NextOffset);

            // the next record should be a separator record
            ReadInt32LengthRecord(data, _records[^1].NextOffset);

            // The data column section follows the Int32-length records directly. A project without any data column holds
            // its terminator alone, so the section decides itself whether it is empty.
            ReadDataColumnSection(data, _records[^1].NextOffset);

            // The window section follows the data column section directly. Its window descriptions are read from the
            // sequential stream, and the preview image that closes a window is taken from the image table read above.
            // That keeps the record list in ascending offset order, which AppendImageTableRecord and
            // FillUpWithUnknownRegionRecords rely on. A project whose windows are notes or folders holds no window
            // description, so its window section is closed by the very same terminator alone.
            ReadWindowSection(data, _records[^1].NextOffset, previewImages);

            // Behind the window section stand the notes of the project, its entry in the results log and its folder
            // structure. How many separator runs stand between the sections is not fixed, so the section skips them itself.
            ReadNoteOrFolderSection(data, _records[^1].NextOffset);

            if (imageTableRecord is not null)
                AppendImageTableRecord(imageTableRecord);


            // for dumping the files we fill the regions of the file that we have not parsed so-far with UnknownRegion records
            FillUpWithUnknownRegionRecords(data);

            return _records.AsReadOnly();
        }




        /// <summary>Reads the header line and the root header that follows it.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <exception cref="InvalidDataException">The header line or root header is invalid or incomplete.</exception>
        [MemberNotNull(nameof(FormatVersion))]
        private void ReadProjectHeader(byte[] data)
        {
            // The file starts with a header line terminated by 0x0a, which is followed by the 7 byte root header.
            int newline = Array.IndexOf(data, (byte)'\n');
            if (newline < 0 || newline > 4096)
                throw new InvalidDataException("The OPJU header line is missing or too long.");
            var parts = Encoding.ASCII.GetString(data, 0, newline).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[0] != "CPYUA" ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var objectCount))
                throw new InvalidDataException("Invalid OPJU header line.");
            FormatVersion = parts[1];
            // The body starts immediately after the newline.
            var BodyOffset = newline + 1;
            _bodyStart = BodyOffset;
            if (data.Length - BodyOffset < 7)
                throw new InvalidDataException("The OPJU root header is truncated.");
            _records.Add(new ProjectHeaderRecord(0, BodyOffset + 7, new ReadOnlyMemory<byte>(data, 0, BodyOffset + 7)));
        }

        public static bool IsValidTLVTag(byte tag) => tag >= 0x80 && tag <= 0xA9;

        /// <summary>Reads a plain TLV record at the given offset and appends it to the record list.</summary>
        TLVRecord ReadTLVRecord(byte[] data, int offset)
        {
            var record = CreateTLVRecord(data, offset);
            _records.Add(record);
            return record;
        }

        /// <summary>Reads a plain TLV record at the given offset without appending it to the record list.</summary>
        static TLVRecord CreateTLVRecord(byte[] data, int offset, int maximumLength = MaxTLVLength)
        {
            if (!(offset + 2 <= data.Length))
                throw new InvalidDataException($"The TLV record at offset {offset:X} is truncated.");
            var tag = data[offset];
            if (!IsValidTLVTag(tag))
                throw new InvalidDataException($"The TLV record at offset {offset:X} has an invalid tag {tag:X2}.");

            var length = data[offset + 1];

            if (!(length <= maximumLength))
                throw new InvalidDataException($"The TLV record at offset {offset:X} has an invalid length {length:X2}.");


            if (!(offset + 2 + length <= data.Length))
                throw new InvalidDataException($"The TLV record at offset {offset:X} is truncated.");

            var payload = new ReadOnlyMemory<byte>(data, offset + 2, length);
            return new TLVRecord { Offset = offset, Tag = tag, Payload = payload };
        }

        bool IsPreviewTLVRecord(IRecord record)
        {
            var expectedTag = FormatVersion == "4.3380" ? 0x84 : 0x81;

            if (record is not TLVRecord tlv)
                return false;
            if (!(tlv.Tag == expectedTag && tlv.Payload.Length == 0x0A))
                return false;
            if (!(tlv.Payload.Slice(0, 8).Span.SequenceEqual(PreviewMarker)))
                return false;

            return true;
        }

        void ReadInt32LengthRecord(byte[] data, int offset)
        {
            if (!(offset + 5 <= data.Length))
                throw new InvalidDataException($"The Int32-length record at offset {offset:X} is truncated.");
            if (!(data[offset + 4] == 0x0A))
                throw new InvalidDataException($"The Int32-length record at offset {offset:X} is missing the trailing 0x0A.");
            var length = BitConverter.ToInt32(data, offset);
            if (!(length >= 0))
                throw new InvalidDataException($"The Int32-length record at offset {offset:X} has a negative length {length}.");
            if (!(offset + 5 + length <= data.Length))
                throw new InvalidDataException($"The Int32-length record at offset {offset:X} is truncated.");

            if (length > 0 && !(data[offset + 5 + length] == 0x0A))
                throw new InvalidDataException($"The Int32-length record at offset {offset:X} is missing the trailing 0x0A after the payload.");

            var payload = new ReadOnlyMemory<byte>(data, offset + 5, length);
            _records.Add(new Int32LengthRecord { Offset = offset, Length = length + 4 + (length > 0 ? 2 : 1), Payload = payload });
        }

        /// <summary>Reads the image table the preview record points to and every image it lists.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="tableOffset">The absolute offset of the image table, 0 when the project has no image table.</param>
        /// <returns>One record per image in ascending offset order, and the table record, which is null when the
        /// project has no image table.</returns>
        /// <remarks>
        /// <para>
        /// The table starts with the number of images, four bytes that hold zero in every file of the fixture corpus,
        /// and the byte count of the entries; that count is always 16 times the number of images. Every entry is a
        /// 64 bit absolute offset followed by a 64 bit length, and every entry has to frame a complete PNG image:
        /// it starts with the signature of the PNG format and ends with the IEND chunk of the PNG format. The entries
        /// need not stand in file order, so they are sorted by their offset before they are checked against each
        /// other for overlap.
        /// </para>
        /// <para>
        /// Neither the table nor an image is announced by anything in front of it, so the pointer of the preview
        /// record is the only way to find them. The images stand inside the window section, one behind every window
        /// description, and in every file of the fixture corpus the table stands behind that section and in front of
        /// the trailing records of the file; the images of one project never overlap each other.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The table is truncated or invalid, an entry does not frame a PNG image, or entries overlap.</exception>
        (List<PngRecord> Images, ImageTableRecord Table) ReadImageTable(byte[] data, long tableOffset)
        {
            // A project that holds nothing but notes or folder windows has neither a preview image nor an image table.
            // Its pointer is zero, which is a missing table rather than a truncated one.
            if (tableOffset == 0)
                return (new List<PngRecord>(), null);

            if (!(tableOffset >= _bodyStart && tableOffset + 16 <= data.Length))
                throw new InvalidDataException($"The image table at offset {tableOffset:X} is outside the body of the project.");

            var table = (int)tableOffset;
            var bytes = data.AsSpan();

            var count = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(table, 8));
            var reserved = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(table + 8, 4));
            var tableLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(table + 12, 4));

            if (reserved != 0)
                throw new InvalidDataException($"The image table at offset {table:X} has the non-zero reserved value {reserved:X8}.");
            if (count == 0)
                throw new InvalidDataException($"The image table at offset {table:X} announces no image.");
            if (count > (ulong)(data.Length - table - 16) / 16)
                throw new InvalidDataException($"The image table at offset {table:X} announces {count} images, which do not fit into the file.");
            if (count * 16 != tableLength)
                throw new InvalidDataException($"The image table at offset {table:X} announces {tableLength} bytes of entries, but {count} entries need {count * 16} bytes.");

            var tableEnd = table + 16 + (int)tableLength;
            var tableRecord = new ImageTableRecord(table, tableEnd - table, new ReadOnlyMemory<byte>(data, table, tableEnd - table), (int)count);

            // Reject the whole index if any entry is out of bounds or does not frame a PNG image. An image is at least
            // as long as the signature and the IEND chunk together.
            var entries = new List<(int Offset, int Length)>((int)count);
            for (int i = 0; i < (int)count; ++i)
            {
                var entry = table + 16 + 16 * i;
                var offset = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(entry, 8));
                var length = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(entry + 8, 8));

                if (!(offset >= (ulong)_bodyStart && offset <= (ulong)data.Length) ||
                    !(length >= (ulong)(PngSignature.Length + PngEnd.Length) && length <= (ulong)(data.Length - (int)offset)) ||
                    (offset < (ulong)tableEnd && offset + length > (ulong)table) ||
                    !bytes.Slice((int)offset, PngSignature.Length).SequenceEqual(PngSignature) ||
                    !bytes.Slice((int)(offset + length) - PngEnd.Length, PngEnd.Length).SequenceEqual(PngEnd))
                {
                    throw new InvalidDataException($"The entry {i} of the image table at offset {table:X} does not frame a PNG image: offset {offset:X}, length {length:X}.");
                }

                entries.Add(((int)offset, (int)length));
            }

            // The entries need not stand in file order, but overlapping images would be ambiguous.
            entries.Sort((x, y) => x.Offset.CompareTo(y.Offset));
            for (int i = 1; i < entries.Count; ++i)
                if (entries[i - 1].Offset + entries[i - 1].Length > entries[i].Offset)
                    throw new InvalidDataException($"The entries of the image table at offset {table:X} overlap at offset {entries[i].Offset:X}.");

            // The images are returned in ascending offset order, because the window section walks them in that order:
            // the image with the smallest offset belongs to the first window description, the next one to the second.
            var images = new List<PngRecord>(entries.Count);
            foreach (var entry in entries)
                images.Add(new PngRecord(entry.Offset, new ReadOnlyMemory<byte>(data, entry.Offset, entry.Length)));

            return (images, tableRecord);
        }

        /// <summary>Appends the record of the image table to the record list.</summary>
        /// <param name="tableRecord">The record of the image table.</param>
        /// <remarks>
        /// The images the table lists are already in the record list: <see cref="ReadWindowSection"/> inserted every
        /// image behind the description of the window it belongs to. The table itself is found by the pointer of the
        /// preview record instead of by reading the sequential stream, and in every file of the fixture corpus it
        /// stands behind every record of that read; a file that stores the table inside the read region would break
        /// the partition of the body the record list holds, so it is rejected.
        /// </remarks>
        void AppendImageTableRecord(ImageTableRecord tableRecord)
        {
            var sequentialEnd = _records[^1].NextOffset;
            if (tableRecord.Offset < sequentialEnd)
                throw new InvalidDataException($"The image table at offset {tableRecord.Offset:X} stands inside the records of the sequential stream, which end at offset {sequentialEnd:X}.");

            _records.Add(tableRecord);
        }

        /// <summary>
        /// Records a leading sequence of zero bytes and, when present, the following line-feed byte as a separator.
        /// </summary>
        /// <remarks>If the zero bytes reach the end of the array, they are recorded as an unknown region.
        /// Returns false without adding a record when the byte at the specified offset is not zero.</remarks>
        /// <param name="data">The byte array to inspect.</param>
        /// <param name="offset">The index at which to begin inspecting the array.</param>
        /// <returns>true if a line-feed byte follows the zero bytes and is included in the separator record; otherwise, false. Furthermore, the next offset to process is returned too.</returns>
        (bool is000ASeparator, int nextOffset) TrySkip000ASeparator(byte[] data, int offset)
        {
            var ptr = offset;
            while (ptr < data.Length && data[ptr] == 0)
                ++ptr;
            // if the next byte is a 0x0A, we also skip that, and put everything in a separator record,
            // if not, we just skip the zero bytes and put them in a separator record
            if (ptr < data.Length && data[ptr] == 0x0A) // is there a 0x0A ?
            {
                var temporaryNext = ptr + 1;
                // then also skip the next zero bytes, but only if at the end there is no 0x0A
                while (ptr < data.Length && data[ptr] == 0)
                    ++ptr;
                if (ptr < data.Length && data[ptr] == 0x0A)
                {
                    // this is the second 0x0A we found, so we use our the offset of our first 0x0A to build a separator record
                    _records.Add(new Separator000ARecord(offset, temporaryNext - offset, new ReadOnlyMemory<byte>(data, offset, temporaryNext - offset)));
                    return (true, temporaryNext);
                }
                else
                {
                    // we found another byte at ptr, so we build a separator until here
                    _records.Add(new Separator000ARecord(offset, ptr - offset, new ReadOnlyMemory<byte>(data, offset, ptr - offset)));
                    return (true, ptr);
                }
            }
            else // we don't found a 0x0A, so this is just a zero bytes filler record
            {
                if (ptr > offset)
                {
                    _records.Add(new ZeroBytesFillerRecord(offset, ptr - offset, new ReadOnlyMemory<byte>(data, offset, ptr - offset)));
                }
                return (false, ptr);
            }
        }


        /// <summary>Reads the data column section: the data columns of the project followed by its terminator.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the first byte of the section.</param>
        /// <remarks>
        /// <para>
        /// The section holds one entry per data column of the project, and the columns follow each other directly.
        /// Whether another column follows is therefore decided by the byte behind the run of the previous column: a
        /// record tag is never zero, so a zero byte can only be the beginning of the terminator
        /// <c>00 00 00 00 00 0A 00</c> that closes the section. Every one of the 607 value blocks of the fixture corpus
        /// is followed either by the zero padding in front of the parent record of the next column or by that terminator,
        /// and the 13 projects without any data column hold the terminator alone.
        /// </para>
        /// <para>
        /// The zero bytes in front of the next column or the terminator are not understood yet; they are emitted as one
        /// unknown region so that the record list stays an exact partition of the file.
        /// </para>
        /// </remarks>
        void ReadDataColumnSection(byte[] data, int offset)
        {
            RequireInsideFile(data, offset, offset);

            var scan = offset;

            while (true)
            {
                // The padding of zero bytes behind the previous column, or in front of the terminator.
                var paddingOffset = scan;
                while (scan < data.Length && data[scan] == 0)
                    ++scan;

                if (scan >= data.Length)
                    throw new InvalidDataException($"The data column section at offset {offset:X} is not terminated.");

                if (data[scan] == 0x0A)
                {
                    // The section is complete: the zero padding is closed by 0A 00, and those bytes together with the
                    // five zero bytes in front of them are the terminator. The window descriptions follow it.
                    RequireBytes(data, scan - (DataColumnSectionTerminator.Length - 2), DataColumnSectionTerminator, "terminator of the data column section");
                    _records.Add(new UnknownRegionRecord(paddingOffset, scan + 2 - paddingOffset, new ReadOnlyMemory<byte>(data, paddingOffset, scan + 2 - paddingOffset)));
                    return;
                }

                if (paddingOffset != scan)
                    _records.Add(new UnknownRegionRecord(paddingOffset, scan - paddingOffset, new ReadOnlyMemory<byte>(data, paddingOffset, scan - paddingOffset)));

                scan = ReadDataColumn(data, scan);
            }
        }

        /// <summary>Reads one data column: its dataset descriptor, the envelope, the value block and the run behind the block.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the parent record that describes the data column.</param>
        /// <returns>The offset of the zero padding in front of the next data column or the terminator of the section.</returns>
        int ReadDataColumn(byte[] data, int offset)
        {
            var parent = ReadParentTLVRecord(data, offset);
            var envelope = ReadTLVRecord(data, parent.NextOffset);
            if (envelope.Payload.Length != 0x18)
                throw new InvalidDataException($"The value block envelope at offset {envelope.Offset:X} has an invalid length {envelope.Payload.Length:X2}.");

            // The eight bytes at payload offset 8 announce the byte count of the value block, or the filler
            // 0x2222222222222222 when the byte count is not stored.
            var declaredLength = BinaryPrimitives.ReadInt64LittleEndian(envelope.Payload.Span.Slice(8, 8));
            if (declaredLength == UndeclaredValueBlockLength)
            {
                declaredLength = 0;
            }

            // The item type is not stored in the value block itself; it comes from the dataset descriptor, which
            // is the child record run of the parent record in front of the envelope.
            var descriptor = GetItemDescriptor(parent);
            var valueBlock = ReadValueBlock(data, envelope.NextOffset, declaredLength, descriptor);

            // The run behind the block holds the string pool of a text numeric column, so it has to be read before the
            // values of the block can be decoded.
            var (sectionEnd, stringPool) = ReadRunBehindValueBlock(data, valueBlock.NextOffset, envelope.Tag);

            // now convert this into a dataset.
            ParseDataSetToDOM(parent, valueBlock, stringPool);

            return sectionEnd;
        }

        /// <summary>Reads the run that follows a value block.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset directly behind the value block.</param>
        /// <param name="envelopeTag">The tag of the envelope of the value block.</param>
        /// <returns>The offset of the zero padding in front of the next data column or the terminator of the section, and
        /// the bytes of the string pool when the run holds one.</returns>
        /// <remarks>
        /// The run is a length prefixed block closed by one separator byte. It holds the two bytes <c>01 00</c> behind
        /// an envelope of tag <c>0x9B</c>, nothing behind an envelope of tag <c>0x9D</c> or <c>0x8B</c>, and the string
        /// pool of the text numeric column behind an envelope of tag <c>0x95</c>; the string pool is not decoded yet. The
        /// separator byte is <c>0A</c>, except behind an envelope of tag <c>0x9D</c> or <c>0x8B</c> where it is <c>00</c>.
        /// All value blocks of the fixture corpus follow this shape; the envelope of tag <c>0x8B</c> occurs once, in front
        /// of the block of the dataset with the unsigned element type of the variation <c>ValueType\Numeric_Binary_Numeric</c>.
        /// </remarks>
        (int NextOffset, ReadOnlyMemory<byte> StringPool) ReadRunBehindValueBlock(byte[] data, int offset, byte envelopeTag)
        {
            RequireInsideFile(data, offset, offset);
            var length = data[offset];
            var contentOffset = offset + 1;

            switch (envelopeTag)
            {
                case 0x9B:
                    if (length != 2)
                        throw new InvalidDataException($"The run behind the value block at offset {offset:X} announces {length} bytes instead of the two bytes 01 00.");
                    RequireBytes(data, contentOffset, new byte[] { 0x01, 0x00 }, "run behind the value block");
                    break;
                case 0x9D:
                case 0x8B:
                    // The envelope of tag 0x8B stands in front of the block of a dataset with a three byte width record,
                    // i.e. an unsigned element type; behind it the run is empty, just like behind an envelope of 0x9D.
                    if (length != 0)
                        throw new InvalidDataException($"The run behind the value block at offset {offset:X} announces {length} bytes, but it is always empty behind an envelope of tag {envelopeTag:X2}.");
                    break;
                case 0x95:
                    if (length == 0)
                        throw new InvalidDataException($"The string pool behind the value block at offset {offset:X} is empty, although the envelope has tag 0x95.");
                    break;
                default:
                    throw new InvalidDataException($"The value block envelope in front of the run at offset {offset:X} has the unexpected tag {envelopeTag:X2}.");
            }

            if (!(contentOffset + length <= data.Length))
                throw new InvalidDataException($"The run behind the value block at offset {offset:X} reaches behind the end of the file.");

            var separatorOffset = contentOffset + length;
            RequireInsideFile(data, separatorOffset, offset);

            var expectedSeparator = envelopeTag is 0x9D or 0x8B ? (byte)0x00 : (byte)0x0A;
            if (data[separatorOffset] != expectedSeparator)
                throw new InvalidDataException($"The run behind the value block at offset {offset:X} is not closed by {(expectedSeparator == 0x0A ? "0x0A" : "0x00")}, but by {data[separatorOffset]:X2}.");

            var runEnd = separatorOffset + 1;
            _records.Add(new UnknownRegionRecord(offset, runEnd - offset, new ReadOnlyMemory<byte>(data, offset, runEnd - offset)));

            // Behind an envelope of tag 0x95 the run is the string pool record of the text numeric column: its tag byte
            // is the last byte of the value block, so the run holds the length byte and the body of the pool.
            return (runEnd, envelopeTag == 0x95 ? new ReadOnlyMemory<byte>(data, offset, 1 + length) : ReadOnlyMemory<byte>.Empty);
        }

        /// <summary>Reads a parent record together with its child records and returns it.</summary>
        ParentRecord ReadParentTLVRecord(byte[] data, int offset)
        {
            if (!(offset + 2 <= data.Length))
                throw new InvalidDataException($"The parent TLV record at offset {offset:X} is truncated.");
            var tag = data[offset];
            if (!IsValidTLVTag(tag))
                throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid tag {tag:X2}.");

            var position = offset + 1;
            if (!TryReadVariableInteger(data, ref position, out var declaredLength))
                throw new InvalidDataException($"The parent TLV record at offset {offset:X} does not store a valid length.");

            // The content has to hold the sub-header length byte, at least one sub-header byte and one child record.
            if (declaredLength < 4)
                throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid declared length {declaredLength:X2}.");

            var payloadOffset = position;
            var payloadEndOffset = position - 1 + (int)declaredLength;

            var payload = new ReadOnlyMemory<byte>(data, payloadOffset, payloadEndOffset - payloadOffset);

            var subheader = payload.Slice(0, 0).ToArray();
            var subHeaderLength = data[payloadOffset];

            if (!IsValidTLVTag(subHeaderLength))
            {
                if (subHeaderLength < 1 || subHeaderLength > declaredLength - 2)
                    throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid sub-header length {subHeaderLength:X2}.");

                subheader = payload.Slice(0, subHeaderLength + 1).ToArray();
            }

            // The children fill the content of the parent record exactly: every child must end behind the previous one
            // and at or before the end of the parent record.
            List<IRecord> children = new List<IRecord>();
            var startOfChildren = payloadOffset + subheader.Length;
            while (startOfChildren < payloadEndOffset)
            {
                if (data[startOfChildren] == 0xC0 && data[startOfChildren + 1] == 0xFF) // is this a 0xC0 0xFF marker or placeholder?
                {
                    // TODO: find out if 0xC0 0xFF is either a marker or a placeholder
                    // for now we just skip it and continue with the next child record
                    children.Add(new UnknownRegionRecord(startOfChildren, 2, new ReadOnlyMemory<byte>(data, startOfChildren, 2)));
                    startOfChildren += 2;
                    continue;
                }

                if (!IsValidTLVTag(data[startOfChildren]))
                    break;

                var child = CreateTLVRecord(data, startOfChildren, byte.MaxValue);
                if (child.NextOffset > payloadEndOffset)
                    throw new InvalidDataException($"The child TLV record at offset {child.Offset:X} of the parent TLV record at offset {offset:X} reaches behind the parent record.");

                children.Add(child);
                startOfChildren = child.NextOffset;
            }
            if (startOfChildren < payloadEndOffset)
            {
                var tail = new UnknownRegionRecord(startOfChildren, payloadEndOffset - startOfChildren, new ReadOnlyMemory<byte>(data, startOfChildren, payloadEndOffset - startOfChildren));
                children.Add(tail);
            }

            var parentRecord = new ParentRecord { Offset = offset, Tag = tag, Payload = payload, SubHeader = subheader, ContentEnd = payloadEndOffset, Children = children };

            _records.Add(parentRecord);
            return parentRecord;
        }

        /// <summary>Reads a value block and determines where it ends.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the 0x0A byte that introduces the value block.</param>
        /// <param name="declaredLength">The byte count the envelope announces for the value block, 0 when it announces none.</param>
        /// <param name="descriptor">The type of the items stored in the value block.</param>
        /// <remarks>
        /// <para>
        /// A value block starts with the 0x0A byte behind its envelope; that byte is not counted by the envelope. The
        /// block itself is the kind byte, the number of items as a variable length integer and then the items.
        /// </para>
        /// <para>
        /// When the envelope announces the byte count, the block ends where the envelope says. When it holds the filler
        /// <c>0x2222222222222222</c> instead, the end has to be computed by walking the items, which is possible for the
        /// item types with a self-terminating encoding, see <see cref="WalkValueBlockItems"/>. Whenever both ends are
        /// available they are cross-checked against each other, which is how the walking rules were verified against
        /// every value block of the fixture corpus that does announce its length.
        /// </para>
        /// </remarks>
        ValueBlockRecord ReadValueBlock(byte[] data, int offset, long declaredLength, ValueBlockItemDescriptor descriptor)
        {
            if (declaredLength < 0 || declaredLength > int.MaxValue)
                throw new InvalidDataException($"The value block at offset {offset:X} has an invalid declared length {declaredLength:X}.");
            if (!(offset + 1 + declaredLength <= data.Length))
                throw new InvalidDataException($"The value block at offset {offset:X} is truncated.");

            if (data[offset] != 0x0A)
                throw new InvalidDataException($"The value block at offset {offset:X} does not start with 0x0A.");

            var position = offset + 1;

            // The kind byte tells whether the block holds the data of a column (0x05) or the strings of a text numeric
            // column (0x04). It does not tell the type of the items, that comes from the dataset descriptor.
            RequireInsideFile(data, position, offset);
            var kind = data[position];
            if (kind != 0x05 && kind != 0x04)
                throw new InvalidDataException($"The value block at offset {offset:X} has an unexpected kind byte {kind:X2}.");
            ++position;

            // The number of items is stored as a variable length integer: seven bits per byte, the least significant
            // group first, and the high bit of every byte but the last is set.
            if (!TryReadVariableInteger(data, ref position, out var itemCount))
                throw new InvalidDataException($"The value block at offset {offset:X} does not store a valid number of items.");

            var walkedEnd = WalkValueBlockItems(data, position, itemCount, descriptor, offset);

            if (walkedEnd < 0)
            {
                // The items of this type do not reveal the end of the block, so only the envelope can bound it.
                if (declaredLength == 0)
                    throw new NotSupportedException($"The value block at offset {offset:X} stores {itemCount} items of type {descriptor.ItemType}, whose encoding does not reveal the end of the block, and the envelope of the block does not announce a length.");

                walkedEnd = offset + 1 + (int)declaredLength;
            }
            else if (declaredLength > 0 && walkedEnd != offset + 1 + (int)declaredLength)
            {
                throw new InvalidDataException($"The items of the value block at offset {offset:X} end at offset {walkedEnd:X}, but the envelope announces the block to end at offset {offset + 1 + (int)declaredLength:X}.");
            }

            var result = new ValueBlockRecord(offset, walkedEnd - offset, new ReadOnlyMemory<byte>(data, offset, walkedEnd - offset), descriptor, itemCount);
            _records.Add(result);
            return result;
        }

        /// <summary>Walks the items of a value block and returns the offset directly behind the last item.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">The offset of the first item, i.e. the offset behind the kind byte and the item count.</param>
        /// <param name="itemCount">The number of items stored in the block.</param>
        /// <param name="descriptor">The type of the items.</param>
        /// <param name="blockOffset">The offset of the introducing 0x0A byte, used for the diagnostics only.</param>
        /// <returns>-1 when the encoding of the item type is not self-terminating, so that only the length announced by
        /// the envelope can bound the block.</returns>
        /// <remarks>
        /// <para>
        /// The numeric item types store their values in runs. A run is introduced by a control value: an even control
        /// value announces a run of equal values, the run holds half as many values as the control value and the value
        /// itself is stored once; an odd control value announces a run of different values, the run holds
        /// <c>control / 2 + 1</c> values.
        /// </para>
        /// <para>
        /// Text columns do not use runs: they store exactly one length prefixed string per row.
        /// </para>
        /// <para>
        /// An integer value is stored in as many bytes as its element width needs: one byte for the 8 bit types, the two
        /// little endian bytes for the 16 bit types, and a 7 bit per byte little endian variable length integer for the
        /// 32 bit types. Signed 32 bit values use zigzag encoding; unsigned 32 bit values use the variable integer
        /// directly. The observed fixtures include all-ones patterns as valid numeric values.
        /// </para>
        /// </remarks>
        static int WalkValueBlockItems(byte[] data, int position, uint itemCount, ValueBlockItemDescriptor descriptor, int blockOffset)
        {
            switch (descriptor.ItemType)
            {
                case ValueBlockItemType.Text:
                    {
                        // One length prefixed string per row. The length byte is below 0x80, an empty cell is the length 0.
                        for (uint i = 0; i < itemCount; ++i)
                        {
                            RequireInsideFile(data, position, blockOffset);
                            var length = data[position];
                            ++position;
                            if (length >= 0x80)
                                throw new InvalidDataException($"The text item {i} of the value block at offset {blockOffset:X} has an invalid length {length:X2}.");

                            position += length;
                            if (position > data.Length)
                                throw new InvalidDataException($"The text item {i} of the value block at offset {blockOffset:X} reaches behind the end of the file.");
                        }
                        return position;
                    }

                case ValueBlockItemType.Single:
                    {
                        // A single is stored in its four raw bytes; a run of equal values stores the value once.
                        var rows = 0u;
                        while (rows < itemCount)
                        {
                            var count = ReadRunControl(data, ref position, itemCount, rows, blockOffset, out var isLiteralRun);
                            position += isLiteralRun ? 4 * (int)count : 4;
                            if (position > data.Length)
                                throw new InvalidDataException($"The single values of the value block at offset {blockOffset:X} reach behind the end of the file.");

                            rows += count;
                        }
                        return position;
                    }

                case ValueBlockItemType.Double:
                    {
                        var rows = 0u;
                        while (rows < itemCount)
                        {
                            var count = ReadRunControl(data, ref position, itemCount, rows, blockOffset, out _);
                            SkipDoubleRun(data, ref position, count, blockOffset);
                            rows += count;
                        }
                        return position;
                    }

                case ValueBlockItemType.Int32:
                case ValueBlockItemType.UInt32:
                case ValueBlockItemType.Int16:
                case ValueBlockItemType.UInt16:
                case ValueBlockItemType.SByte:
                case ValueBlockItemType.Byte:
                    {
                        // A run of equal values stores its value once, a run of different values stores every value; both
                        // use the same encoding. An 8 bit value is one raw byte, a 16 bit value is its two little endian
                        // bytes, and a 32 bit value is a 7 bit per byte little endian variable length integer - the width
                        // of the element selects the encoding, see the measurements in Findings.md.
                        var rows = 0u;
                        while (rows < itemCount)
                        {
                            var count = ReadRunControl(data, ref position, itemCount, rows, blockOffset, out var isLiteralRun);
                            var storedValues = isLiteralRun ? count : 1u;
                            for (uint i = 0; i < storedValues; ++i)
                            {
                                switch (descriptor.ElementWidth)
                                {
                                    case 1:
                                        ++position;
                                        break;
                                    case 2:
                                        position += 2;
                                        break;
                                    case 4:
                                        if (!TryReadVariableInteger(data, ref position, out _))
                                            throw new InvalidDataException($"The {descriptor.ItemType} value {i} of the run of the value block at offset {blockOffset:X} is not a valid variable length integer.");
                                        break;
                                    default:
                                        throw new InvalidDataException($"The value block at offset {blockOffset:X} stores {descriptor.ItemType} values of the unsupported element width {descriptor.ElementWidth:X2}.");
                                }

                                if (position > data.Length)
                                    throw new InvalidDataException($"The {descriptor.ItemType} values of the value block at offset {blockOffset:X} reach behind the end of the file.");
                            }

                            rows += count;
                        }
                        return position;
                    }

                case ValueBlockItemType.TextNumeric:
                    {
                        // A text numeric column mixes numbers, blanks and references into the string pool of the column.
                        // A run starts with ff ff, a standalone number with 00 00 and a standalone reference with 01 00.
                        // Reference zero is a blank. The block is closed by the two byte terminator ce fa.
                        var rows = 0u;
                        while (rows < itemCount)
                        {
                            if (data.Length - position < 3)
                                throw new InvalidDataException($"The text numeric items of the value block at offset {blockOffset:X} are truncated at offset {position:X}.");

                            if (data[position] == 0xFF && data[position + 1] == 0xFF)
                            {
                                position += 2;
                                if (!TryReadVariableInteger(data, ref position, out var count) || count == 0 || rows + count > itemCount)
                                    throw new InvalidDataException($"The row run of the text numeric value block at offset {blockOffset:X} announces an invalid number of rows.");

                                RequireInsideFile(data, position, blockOffset);
                                var kind = data[position];
                                ++position;

                                if (kind == 0)
                                {
                                    // The rows of the run carry their own run controls, exactly like a numeric value block does.
                                    SkipDoubleRows(data, ref position, count, blockOffset);
                                }
                                else if (kind == 1)
                                {
                                    RequireInsideFile(data, position, blockOffset);

                                    // References use the same literal/repeated run controls as numeric rows; zero
                                    // is a blank reference, not a string in the pool.
                                    for (var referenceRows = 0u; referenceRows < count;)
                                    {
                                        var referenceCount = ReadRunControl(data, ref position, count, referenceRows, blockOffset, out var isLiteralRun);
                                        var storedReferences = isLiteralRun ? referenceCount : 1u;
                                        if (storedReferences > data.Length - position)
                                            throw new InvalidDataException($"The string references of the value block at offset {blockOffset:X} reach behind the end of the file.");
                                        position += (int)storedReferences;
                                        referenceRows += referenceCount;
                                    }
                                }
                                else
                                {
                                    throw new InvalidDataException($"The row run of the text numeric value block at offset {blockOffset:X} has the unknown kind byte {kind:X2}.");
                                }

                                rows += count;
                            }
                            else if (data[position] == 0x00 && data[position + 1] == 0x00)
                            {
                                position += 2;
                                SkipCompactDouble(data, ref position, blockOffset);
                                ++rows;
                            }
                            else if (data[position] == 0x01 && data[position + 1] == 0x00)
                            {
                                position += 3;
                                ++rows;
                            }
                            else
                            {
                                throw new InvalidDataException($"The text numeric value block at offset {blockOffset:X} continues with the unexpected bytes {data[position]:X2} {data[position + 1]:X2} at offset {position:X}.");
                            }
                        }

                        if (!(position + 1 < data.Length && data[position] == 0xCE && data[position + 1] == 0xFA))
                            throw new InvalidDataException($"The text numeric items of the value block at offset {blockOffset:X} are not closed by CE FA at offset {position:X}.");

                        return position + 2;
                    }

                default:
                    // Complex numbers and the datasets whose descriptor could not be read store their items in a way
                    // that does not reveal the end of the block.
                    return -1;
            }
        }

        /// <summary>Reads the control value of a run and reports how many values the run holds.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the control value, on output the offset directly behind it.</param>
        /// <param name="itemCount">The number of items stored in the value block.</param>
        /// <param name="rowsConsumed">The number of items already walked.</param>
        /// <param name="blockOffset">The offset of the introducing 0x0A byte, used for the diagnostics only.</param>
        /// <param name="isLiteralRun">Whether the run holds different values instead of one repeated value.</param>
        /// <returns>The number of values of the run.</returns>
        static uint ReadRunControl(byte[] data, ref int position, uint itemCount, uint rowsConsumed, int blockOffset, out bool isLiteralRun)
        {
            RequireInsideFile(data, position, blockOffset);
            if (!TryReadVariableInteger(data, ref position, out var control))
                throw new InvalidDataException($"The value block at offset {blockOffset:X} does not store a valid run control value.");

            isLiteralRun = (control & 1) != 0;

            // An even control value announces control/2 equal values, an odd one announces control/2 + 1 different values.
            var count = control / 2 + (isLiteralRun ? 1u : 0u);
            if (count == 0 || rowsConsumed + count > itemCount)
                throw new InvalidDataException($"The run control value {control} of the value block at offset {blockOffset:X} announces {count} values, although only {itemCount - rowsConsumed} value(s) of {itemCount} are missing.");

            return count;
        }

        /// <summary>Skips exactly the given number of double values, reading the run controls of the rows.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the first run control, on output the offset behind the last row.</param>
        /// <param name="rowCount">The number of rows to skip.</param>
        /// <param name="blockOffset">The offset of the introducing 0x0A byte, used for the diagnostics only.</param>
        static void SkipDoubleRows(byte[] data, ref int position, uint rowCount, int blockOffset)
        {
            for (var rows = 0u; rows < rowCount;)
            {
                var count = ReadRunControl(data, ref position, rowCount, rows, blockOffset, out _);
                SkipDoubleRun(data, ref position, count, blockOffset);
                rows += count;
            }
        }

        /// <summary>Skips the bytes of one run of double values.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the first byte of the run, on output the offset directly behind it.</param>
        /// <param name="count">The number of values the run holds.</param>
        /// <param name="blockOffset">The offset of the introducing 0x0A byte, used for the diagnostics only.</param>
        /// <remarks>
        /// A run of equal values stores its single value once, introduced by the marker byte <c>0x65</c> for "this cell and
        /// the rest of the column are empty" or by a tag that announces how many of the eight bytes of the double are
        /// stored. A run of different values starts with <c>0x0C</c>; every value is then stored as the xor of a prediction
        /// and a small difference, two values sharing one pair byte.
        /// </remarks>
        static void SkipDoubleRun(byte[] data, ref int position, uint count, int blockOffset)
        {
            RequireInsideFile(data, position, blockOffset);
            var marker = data[position];

            if (marker != 0x0C)
            {
                ++position;
                if (marker == 0x65)
                {
                    // an empty cell has no further bytes
                }
                else
                {
                    SkipCompactDouble(data, ref position, blockOffset, marker);
                }

                return;
            }

            ++position;

            byte pairByte = 0;
            for (uint i = 0; i < count; ++i)
            {
                if ((i & 1) == 0)
                {
                    RequireInsideFile(data, position, blockOffset);
                    pairByte = data[position];
                    ++position;
                }

                var code = (i & 1) == 0 ? (pairByte & 0x0F) : (pairByte >> 4);
                var size = code & 0x07;
                if (size >= 4)
                    ++size;

                position += size;
                if (position > data.Length)
                    throw new InvalidDataException($"The literal run of double values of the value block at offset {blockOffset:X} reaches behind the end of the file.");
            }
        }

        /// <summary>Skips a double value that is stored with a reduced number of high order bytes.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the tag byte, on output the offset directly behind the value.</param>
        /// <param name="blockOffset">The offset of the introducing 0x0A byte, used for the diagnostics only.</param>
        /// <param name="tag">The tag byte of the value; it is read from the position when it is not given.</param>
        static void SkipCompactDouble(byte[] data, ref int position, int blockOffset, byte? tag = null)
        {
            byte marker;
            if (tag is { } announced)
            {
                marker = announced;
            }
            else
            {
                RequireInsideFile(data, position, blockOffset);
                marker = data[position];
                ++position;
            }

            // The compact tag announces the number of stored high order bytes in increments of nine.
            var storedBytes = (marker - 8) / 9;
            if (marker < 8 || storedBytes < 1 || storedBytes > 8 || (marker - 8) % 9 != 0)
                throw new InvalidDataException($"The double value of the value block at offset {blockOffset:X} has the invalid compact tag {marker:X2}.");

            position += storedBytes;
            if (position > data.Length)
                throw new InvalidDataException($"The double value with the compact tag {marker:X2} of the value block at offset {blockOffset:X} reaches behind the end of the file.");
        }

        /// <summary>Determines the type of the items of the value block that follows the given parent record.</summary>
        /// <param name="parent">The parent record in front of the envelope of the value block.</param>
        /// <remarks>
        /// The value block itself does not store the type of its items. The type comes from the dataset descriptor, which
        /// is the run of child records of the parent record in front of the envelope: the record with tag 0x85 announces
        /// the width of an element, and a record in front of it announces the base type and the sub type of the dataset.
        /// A width record of three bytes announces an unsigned type.
        /// </remarks>
        static ValueBlockItemDescriptor GetItemDescriptor(ParentRecord parent)
        {
            var children = parent.Children;

            // Tag 0x85 is used for other properties too - the float 1.0 for example is stored as 85 02 F0 3F - so the
            // payload has to be checked for being a plausible element width.
            var widthIndex = -1;
            for (int i = 0; i < children.Count; ++i)
            {
                if (children[i] is not TLVRecord child || child.Tag != 0x85)
                    continue;

                var payload = child.Payload.Span;
                if (payload.Length is < 1 or > 3)
                    continue;

                if (!(payload[0] == 1 || payload[0] == 2 || payload[0] == 4 || payload[0] == 8 || payload[0] == 0x0A || payload[0] == 0x10 || payload[0] == 0x32))
                    continue;

                widthIndex = i;
                break;
            }

            if (widthIndex < 0)
                return ValueBlockItemDescriptor.Unknown;

            var widthPayload = ((TLVRecord)children[widthIndex]).Payload.Span;
            var width = widthPayload[0];
            var isUnsigned = widthPayload.Length == 3;

            // The type header stands in front of the width record. It either announces the base type and the sub type
            // (tags 0x81 and 0x86) or - for the datasets whose base type is the ordinary one - only the sub type
            // (tags 0x82 and 0x87).
            // The marker record 84 in front of the width record announces how many rows of the dataset hold a value; the
            // rows behind it are stored as zero although the sheet provides them. Without the marker the dataset holds
            // no value at all.
            var populatedExtent = 0;
            for (int i = widthIndex - 1; i >= 0; --i)
            {
                if (children[i] is TLVRecord marker && marker.Tag == 0x84 && marker.Payload.Length == 1)
                {
                    populatedExtent = marker.Payload.Span[0];
                    break;
                }
            }

            for (int i = 0; i < widthIndex; ++i)
            {
                if (children[i] is not TLVRecord child)
                    continue;

                var payload = child.Payload.Span;
                int baseType;
                int subType;
                if ((child.Tag == 0x81 || child.Tag == 0x86) && payload.Length >= 4 && payload[2] == 3)
                {
                    baseType = payload[0];
                    subType = payload[1];
                }
                else if ((child.Tag == 0x82 || child.Tag == 0x87) && payload.Length == 3 && payload[1] == 3)
                {
                    baseType = -1;
                    subType = payload[0];
                }
                else
                {
                    continue;
                }

                return ClassifyItemType(baseType, subType, width, isUnsigned) with { PopulatedExtent = populatedExtent };
            }

            return ValueBlockItemDescriptor.Unknown;
        }

        /// <summary>Maps the base type, the sub type and the element width of a dataset to the type of its items.</summary>
        static ValueBlockItemDescriptor ClassifyItemType(int baseType, int subType, int width, bool isUnsigned)
        {
            var itemType = ValueBlockItemType.Unknown;

            if (width == 8 && (baseType == 0x01 || baseType == 0x10) && subType >= 0x40 && subType <= 0x6F)
            {
                itemType = ValueBlockItemType.Double;
            }
            else if (width == 8 && baseType < 0 && (subType == 0x50 || subType == 0x60))
            {
                itemType = ValueBlockItemType.Double;
            }
            else if (baseType >= 0)
            {
                switch ((baseType, width))
                {
                    case (0x21, 0x32): itemType = ValueBlockItemType.Text; break;
                    case (0x20, 0x32): itemType = ValueBlockItemType.Text; break;
                    // An element width of ten bytes is used by no other dataset type, so it alone announces a
                    // text/numeric column. The base type byte of such a column varies with the format history of the
                    // column: the fixture corpus holds the base types 0x20, 0x21 and 0x30, always with the sub type 0x61.
                    case (_, 0x0A): itemType = ValueBlockItemType.TextNumeric; break;
                    case (0x03, 0x04): itemType = ValueBlockItemType.Single; break;
                    case (0x01, 0x10): itemType = ValueBlockItemType.Complex; break;
                    case (0x01, 0x04): itemType = isUnsigned ? ValueBlockItemType.UInt32 : ValueBlockItemType.Int32; break;
                    case (0x03, 0x02): itemType = isUnsigned ? ValueBlockItemType.UInt16 : ValueBlockItemType.Int16; break;
                    case (0x21, 0x01): itemType = isUnsigned ? ValueBlockItemType.Byte : ValueBlockItemType.SByte; break;
                }
            }

            return new ValueBlockItemDescriptor(itemType, baseType, subType, width, isUnsigned);
        }

        /// <summary>
        /// Reads the window section: one entry per described window of the project, every entry closed by the preview
        /// image of that window, and the terminator that closes the section.
        /// </summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset directly behind the terminator of the data column section.</param>
        /// <param name="previewImages">The preview images of the project in ascending offset order.</param>
        /// <remarks>
        /// <para>
        /// Whether a window exists is decided by the same rule that ends the data column section: a record tag is never
        /// zero, so a zero byte behind the data column section can only be the padding of another terminator, which
        /// closes an empty window section. Of the 233 files of the fixture corpus, 226 hold the description of a window
        /// directly behind the data column section, and the seven files without any window hold that terminator: the
        /// five variations of <c>NumberOfFolders</c>, which hold folders only, and the two files <c>OneNote</c> and
        /// <c>TwoNotes</c>, which hold nothing but notes windows. A notes window is not described by a window
        /// description record, because it carries its name in a record behind its description instead of in a name field.
        /// Such a window has no preview image either, so a project without window descriptions has no image table at all.
        /// </para>
        /// <para>
        /// The entry of a window ends with the preview image of that window. Behind the description stand the long name
        /// and the comment of the window and further entries of the window, and behind them stands the PNG image that
        /// the image table of the project announces. The images follow the order of the window descriptions: the image
        /// with the smallest offset belongs to the first description, the next one to the second description, and so on.
        /// A single 0x0A byte closes the image, and directly behind that byte stands either the description of the next
        /// window or the terminator of the section. In all 226 projects that describe a window, the number of window
        /// descriptions and the number of images of the image table are equal, and the image with index k always stands
        /// behind the description with index k and in front of the description with index k+1. Nothing in front of a
        /// window description announces the offset of the next description, so the image table is the only way to reach it.
        /// </para>
        /// <para>
        /// The byte run between a description and its preview image is not understood yet: it begins with the long name
        /// and the comment of the window, which are framed by their own byte count, and continues with entries whose
        /// framing is unknown. Those bytes are left to <see cref="FillUpWithUnknownRegionRecords"/>.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">Neither a window description nor the terminator of the section follows,
        /// a window description has no preview image left, a preview image stands inside the description that precedes it,
        /// or a preview image is not closed by 0x0A.</exception>
        void ReadWindowSection(byte[] data, int offset, List<PngRecord> previewImages)
        {
            RequireInsideFile(data, offset, offset);

            for (int imageIndex = 0; ; ++imageIndex)
            {
                // A window description never starts with a zero byte, so the zero byte can only be the padding of the
                // terminator that closes the section. The very same terminator closes an empty window section, and the
                // sections behind it are not read yet, so the terminator is emitted as an unknown region.
                if (data[offset] == 0)
                {
                    if (!(previewImages.Count == 0 || imageIndex == previewImages.Count))
                        throw new InvalidDataException($"The window section is closed after {imageIndex} windows, but the image table of the project announces {previewImages.Count} preview images.");

                    RequireBytes(data, offset, DataColumnSectionTerminator, "terminator of the window section");
                    _records.Add(new UnknownRegionRecord(offset, DataColumnSectionTerminator.Length, new ReadOnlyMemory<byte>(data, offset, DataColumnSectionTerminator.Length)));
                    return;
                }

                var window = WindowRecord.Read(data, offset);
                _records.Add(window);

                ParseWindowRecordToDOM(window);

                // The preview image closes the entry of this window. Its offset is the one the image table announces,
                // because the images of the project stand in the order of the window descriptions.
                if (!(imageIndex < previewImages.Count))
                    throw new InvalidDataException($"The window description at offset {window.Offset:X} is not closed by a preview image: the image table of the project announces only {previewImages.Count} images.");

                var image = previewImages[imageIndex];
                if (!(image.Offset >= window.NextOffset))
                    throw new InvalidDataException($"The preview image at offset {image.Offset:X} of the window description at offset {window.Offset:X} stands inside that description.");

                // The area between the description and the image holds the long name and the comment of the window and,
                // for a worksheet, the description and the name of its sheet.
                ReadWindowArea(data, window, image.Offset);

                _records.Add(image);

                // A single 0x0A byte behind the image closes it; the description of the next window or the terminator
                // of the section follows it directly.
                var behindImage = image.NextOffset;
                if (!(behindImage < data.Length && data[behindImage] == 0x0A))
                    throw new InvalidDataException($"The preview image at offset {image.Offset:X} of the window description at offset {window.Offset:X} is not closed by 0x0A.");

                offset = behindImage + 1;
                if (!(offset < data.Length))
                    throw new InvalidDataException($"The window section is not terminated behind the preview image at offset {image.Offset:X}.");
            }
        }



        /// <summary>Reads the section that holds the notes of the project, its entry in the results log and its folder structure.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the first byte behind the window section.</param>
        /// <remarks>
        /// <para>
        /// The section holds one entry per notes window of the project, followed by the entry of the project in the
        /// results log, the terminator of the section and the project tree. The project tree is the only place that
        /// names the folders of the project and the books, matrices, graphs and notes it holds, so it is also the place
        /// where the sheet names of a project are declared.
        /// </para>
        /// <para>
        /// How many separator runs stand between the window section and this section is not fixed: the projects of the
        /// fixture corpus hold three or four of them, so they are skipped here until a record follows. The entries of the
        /// section then follow each other directly, and as in the data column section a record tag is never zero: a zero
        /// byte can only be the padding of the terminator that closes the section.
        /// </para>
        /// <para>
        /// A notes description and the description of the results log entry are told apart by the first byte of their
        /// payload, which is <c>0x01</c> in a notes description and <c>0x9D</c> in the results log description. All 247
        /// projects of the fixture corpus hold exactly one results log entry, and 4 of them hold the 5 notes entries.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The section holds no results log entry, an entry does not have the shape
        /// described in <see cref="ReadNoteEntry"/> or <see cref="ReadResultsLogEntry"/>, the terminator is missing, or the
        /// project tree does not frame a block that stays inside the file.</exception>
        void ReadNoteOrFolderSection(byte[] data, int offset)
        {
            // The separator runs in front of the section are not counted, so they are skipped until a record follows.
            for (; ; )
            {
                var (isSeparator, nextOffset) = TrySkip000ASeparator(data, offset);
                offset = nextOffset;
                if (!isSeparator)
                    break;
            }

            RequireInsideFile(data, offset, offset);

            // The notes entries follow each other directly. The zero byte that introduces the padding of the terminator
            // is what closes the run, and the results log entry is the last entry of the section.
            while (data[offset] != 0 && !IsResultsLogDescription(data, offset))
                offset = ReadNoteEntry(data, offset);

            var behindResultsLog = ReadResultsLogEntry(data, offset);

            RequireBytes(data, behindResultsLog, NoteSectionTerminator, "terminator of the note and folder section");
            _records.Add(new NoteSectionTerminatorRecord(behindResultsLog, NoteSectionTerminator.Length, new ReadOnlyMemory<byte>(data, behindResultsLog, NoteSectionTerminator.Length)));

            ReadProjectTree(data, behindResultsLog + NoteSectionTerminator.Length);
        }

        /// <summary>Tells whether the record at the given offset is the description of the entry in the results log.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the tag of the description.</param>
        /// <remarks>The description of the entry in the results log is the only description of the section whose payload
        /// starts with <c>0x9D</c>; the payload of a notes description starts with <c>0x01</c>.</remarks>
        static bool IsResultsLogDescription(byte[] data, int offset)
        {
            if (!(offset + 2 < data.Length) || data[offset] != 0x80)
                return false;

            var position = offset + 1;
            return TryReadVariableInteger(data, ref position, out var declaredLength) && declaredLength >= 2 && position < data.Length && data[position] == 0x9d;
        }

        /// <summary>Reads one notes entry: its description, its name, its text and the block that closes the entry.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the tag of the notes description.</param>
        /// <returns>The offset directly behind the block that closes the entry.</returns>
        /// <remarks>
        /// <para>
        /// A notes description carries neither its name nor its text: the declared length of the description ends one
        /// byte before the name record, and the tag byte of that name record (<c>0x93</c> or <c>0x96</c>) is the last
        /// byte the declared length counts, just like the length byte of a <see cref="ParentRecord"/> counts one byte
        /// more than its payload. Behind the description stand the name record <c>&lt;93|96&gt; &lt;length&gt;
        /// &lt;name&gt; 00 0A</c>, the text <c>&lt;length&gt; &lt;text&gt; 00 0A</c> and the block that closes the entry.
        /// The length of the name and of the text counts their terminating zero byte.
        /// </para>
        /// <para>
        /// The closing block has no byte count of its own. In the 5 notes entries of the fixture corpus it holds always
        /// the same <see cref="NoteEntryBlockLength"/> bytes, which start with <c>3D</c> and are closed by <c>00 0A</c>,
        /// so the block is framed by that shape instead of by a length.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The description is truncated, does not start with <c>01</c>, is not
        /// followed by the name record, or the name, the text or the closing block does not have the described shape.</exception>
        int ReadNoteEntry(byte[] data, int offset)
        {
            if (!(offset + 2 <= data.Length))
                throw new InvalidDataException($"The notes description at offset {offset:X} is truncated.");

            var tag = data[offset];
            if (!IsValidTLVTag(tag))
                throw new InvalidDataException($"The notes description at offset {offset:X} has an invalid tag {tag:X2}.");

            var position = offset + 1;
            if (!TryReadVariableInteger(data, ref position, out var declaredLength) || declaredLength < 2)
                throw new InvalidDataException($"The notes description at offset {offset:X} has no valid declared length.");

            var payloadOffset = position;
            if (!(payloadOffset + declaredLength <= data.Length))
                throw new InvalidDataException($"The notes description at offset {offset:X} reaches behind the end of the file.");

            if (!(data[payloadOffset] == 0x01))
                throw new InvalidDataException($"The notes description at offset {offset:X} does not start with 01, but with {data[payloadOffset]:X2}.");

            // The tag of the name record is the last byte the declared length counts, and the name itself stands behind it.
            var nameTagOffset = payloadOffset + (int)declaredLength - 1;
            var nameTag = data[nameTagOffset];
            if (!(nameTag is 0x93 or 0x96))
                throw new InvalidDataException($"The notes description at offset {offset:X} does not carry the name record 93 or 96 at offset {nameTagOffset:X}, but {nameTag:X2}.");

            var name = ReadNulTerminatedRun(data, nameTagOffset + 1, "name of the notes window at offset " + offset.ToString("X"));
            var text = ReadNulTerminatedRun(data, name.NextOffset, "text of the notes window at offset " + offset.ToString("X"));

            // The block that closes the entry is not framed by a length; it is recognized by its first and its last bytes.
            var blockOffset = text.NextOffset;
            if (!(blockOffset + NoteEntryBlockLength <= data.Length))
                throw new InvalidDataException($"The block behind the text of the notes window at offset {offset:X} is truncated.");

            if (!(data[blockOffset] == 0x3d && data[blockOffset + NoteEntryBlockLength - 2] == 0x00 && data[blockOffset + NoteEntryBlockLength - 1] == 0x0a))
                throw new InvalidDataException($"The block behind the text of the notes window at offset {offset:X} does not start with 3D and is not closed by 00 0A.");

            var endOffset = blockOffset + NoteEntryBlockLength;
            var noteRecord = new NoteRecord(offset, tag, new ReadOnlyMemory<byte>(data, offset, endOffset - offset), name.Value, text.Value);
            _records.Add(noteRecord);
            AddNoteToDOM(noteRecord);
            return endOffset;
        }

        /// <summary>Reads the entry of the project in the results log: its description, its name and its text.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the tag of the description.</param>
        /// <returns>The offset directly behind the entry.</returns>
        /// <remarks>
        /// <para>
        /// The description of this entry counts its payload exactly, in contrast to a notes description: its payload
        /// starts with <c>9D</c> and ends with <c>B5</c>, holding two identical 8 byte identifiers of the project in all
        /// but three of the 247 projects of the fixture corpus. Behind the description stand the name and the text, and
        /// both have no record tag of their own: they are framed by their byte count alone, which counts the terminating
        /// zero byte, and are closed by a single <c>0A</c> byte. The name is <c>ResultsLog</c> in every project of the
        /// fixture corpus, and its text is empty there.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The description is truncated, does not start with <c>9D</c> and end with
        /// <c>B5</c>, or the name and the text behind it do not have the described shape.</exception>
        int ReadResultsLogEntry(byte[] data, int offset)
        {
            if (!(offset + 2 <= data.Length))
                throw new InvalidDataException($"The description of the results log entry at offset {offset:X} is truncated.");

            var tag = data[offset];
            if (!IsValidTLVTag(tag))
                throw new InvalidDataException($"The results log entry at offset {offset:X} has an invalid tag {tag:X2}.");

            var position = offset + 1;
            if (!TryReadVariableInteger(data, ref position, out var declaredLength) || declaredLength < 2)
                throw new InvalidDataException($"The results log entry at offset {offset:X} has no valid declared length.");

            var payloadOffset = position;
            var payloadEndOffset = payloadOffset + (int)declaredLength;
            if (!(payloadEndOffset <= data.Length))
                throw new InvalidDataException($"The results log entry at offset {offset:X} reaches behind the end of the file.");

            if (!(data[payloadOffset] == 0x9d && data[payloadEndOffset - 1] == 0xb5))
                throw new InvalidDataException($"The description of the results log entry at offset {offset:X} does not start with 9D and end with B5.");

            var name = ReadNulTerminatedRun(data, payloadEndOffset, "name of the results log entry at offset " + offset.ToString("X"));
            if (!(name.Value == "ResultsLog"))
                throw new InvalidDataException($"The entry at offset {offset:X} is not the entry of the results log, but the entry \"{name.Value}\".");

            var text = ReadNulTerminatedRun(data, name.NextOffset, "text of the results log entry at offset " + offset.ToString("X"));

            _records.Add(new ResultsLogRecord(offset, tag, new ReadOnlyMemory<byte>(data, offset, text.NextOffset - offset), name.Value, text.Value));
            return text.NextOffset;
        }

        /// <summary>Reads the project tree: the block that names the folders of the project and the windows they hold.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the byte count of the block.</param>
        /// <remarks>
        /// <para>
        /// The block is introduced by its byte count as a 32 bit little-endian integer, a <c>0A</c> byte and the marker
        /// <c>80 06 04 DE 36 10 03 89</c>. Like the length byte of a <see cref="ParentRecord"/>, the byte count counts
        /// one byte more than the run behind it, so the block ends at <c>offset + 1 + declaredLength</c>. That end is
        /// proven by the image table: in all 226 projects of the fixture corpus that hold an image table, the byte the
        /// byte count announces is the offset the pointer of the preview record announces for the table.
        /// </para>
        /// <para>
        /// The entries of the block are not read yet: a folder entry names a folder and announces the number of the
        /// windows and sub folders it holds, and every window of the project is listed by one of them. The bytes of the
        /// block are therefore kept as the payload of the record.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The block is truncated, is not introduced by <c>0A</c> and its marker, or
        /// its byte count does not frame a block that stays inside the file.</exception>
        void ReadProjectTree(byte[] data, int offset)
        {
            if (!(offset + 5 + ProjectTreeMarker.Length <= data.Length))
                throw new InvalidDataException($"The project tree at offset {offset:X} is truncated.");

            var declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
            var endOffset = offset + 1 + (int)declaredLength;
            if (!(declaredLength >= ProjectTreeMarker.Length && endOffset <= data.Length))
                throw new InvalidDataException($"The project tree at offset {offset:X} announces {declaredLength} bytes, which reaches behind the end of the file.");

            if (!(data[offset + 4] == 0x0a))
                throw new InvalidDataException($"The project tree at offset {offset:X} is not introduced by 0A, but by {data[offset + 4]:X2}.");

            RequireBytes(data, offset + 5, ProjectTreeMarker, "marker of the project tree");

            var tree = new ProjectTreeRecord(offset, endOffset - offset, new ReadOnlyMemory<byte>(data, offset, endOffset - offset), (int)declaredLength);
            _records.Add(tree);
            ApplyProjectTree(tree);
        }

        /// <summary>Reads a byte run that is framed by its byte count, holds a terminating zero byte and is closed by <c>0A</c>.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the byte count of the run.</param>
        /// <param name="what">A description of the run for the exception message.</param>
        /// <returns>The decoded text and the offset directly behind the closing <c>0A</c> byte.</returns>
        /// <remarks>The byte count counts the terminating zero byte, so the text itself is one byte shorter.</remarks>
        /// <exception cref="InvalidDataException">The run is truncated, is not terminated by <c>00</c> or not closed by <c>0A</c>.</exception>
        static (string Value, int NextOffset) ReadNulTerminatedRun(byte[] data, int offset, string what)
        {
            var position = offset;
            if (!TryReadVariableInteger(data, ref position, out var length) || length < 1)
                throw new InvalidDataException($"The {what} at offset {offset:X} has no valid byte count.");

            if (!(position + length <= data.Length))
                throw new InvalidDataException($"The {what} at offset {offset:X} reaches behind the end of the file.");

            if (!(data[position + length - 1] == 0x00))
                throw new InvalidDataException($"The {what} at offset {offset:X} is not terminated by 00.");

            var value = Encoding.UTF8.GetString(data, position, (int)length - 1);
            position += (int)length;

            if (!(position < data.Length && data[position] == 0x0a))
                throw new InvalidDataException($"The {what} at offset {offset:X} is not closed by 0A.");

            return (value, position + 1);
        }


        /// <summary>
        /// Fills gaps between known records with unknown-region records.
        /// </summary>
        /// <param name="data">The source data containing the parsed regions.</param>
        void FillUpWithUnknownRegionRecords(byte[] data)
        {
            if (_records.Count == 0)
            {
                _records.Add(new UnknownRegionRecord(0, data.Length, new ReadOnlyMemory<byte>(data, 0, data.Length)));
                return;
            }

            int currentStart = 0;

            for (int i = 0; i < _records.Count; i++)
            {
                var record = _records[i];
                if (record.Offset > currentStart)
                {
                    _records.Insert(i, new UnknownRegionRecord(currentStart, record.Offset - currentStart, new ReadOnlyMemory<byte>(data, currentStart, record.Offset - currentStart)));
                    i++;
                }
                currentStart = record.NextOffset;
            }

            if (currentStart < data.Length)
            {
                _records.Add(new UnknownRegionRecord(currentStart, data.Length - currentStart, new ReadOnlyMemory<byte>(data, currentStart, data.Length - currentStart)));
            }
        }

        /// <summary>Throws when the position does not point into the file data.</summary>
        static void RequireInsideFile(byte[] data, int position, int blockOffset)
        {
            if (!(position < data.Length))
                throw new InvalidDataException($"The value block at offset {blockOffset:X} reaches behind the end of the file.");
        }

        /// <summary>Reads a 7 bit per byte little-endian unsigned integer, as used for item counts and run controls.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the value, on output the offset directly behind it.</param>
        /// <param name="value">The decoded value.</param>
        /// <returns><see langword="true"/> if a complete value was read; otherwise, <see langword="false"/>.</returns>
        static bool TryReadVariableInteger(byte[] data, ref int position, out uint value)
        {
            value = 0;
            uint factor = 1;
            for (int i = 0; i < 5; ++i)
            {
                if (position >= data.Length)
                    return false;

                byte current = data[position++];
                if (current < 0x80)
                {
                    value += factor * current;
                    return true;
                }
                else
                {
                    value += factor * (uint)(current & 0x7f);
                    factor <<= 7;
                }
            }

            return false;
        }


        /// <summary>Throws when the bytes at the given position are not the expected ones.</summary>
        static void RequireBytes(byte[] data, int position, ReadOnlySpan<byte> expected, string what)
        {
            if (!(position >= 0 && position + expected.Length <= data.Length) || !data.AsSpan(position, expected.Length).SequenceEqual(expected))
                throw new InvalidDataException($"The {what} at offset {position:X} is not {BitConverter.ToString(expected.ToArray()).Replace('-', ' ')}.");
        }

        #region Records

        /// Interface for the record type used in .opju files.
        /// </summary>
        public interface IRecord
        {
            /// <summary>Gets the byte offset from the beginning of the file.</summary>
            public int Offset { get; }

            /// <summary>
            /// The offset of the next record.
            /// </summary>
            public int NextOffset { get; }

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public virtual void Dump(TextWriter writer)
            {
                writer.WriteLine($"Offset: {Offset:X}, NextOffset: {NextOffset:X}");
            }
        }


        /// <summary>A candidate length-prefixed value in the project stream.</summary>
        /// <param name="Offset">The byte offset from the beginning of the file.</param>
        /// <param name="Tag">The value tag.</param>
        /// <param name="Payload">The bytes following the tag and length.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public record TLVRecord : IRecord
        {
            public required int Offset { get; init; }

            public required byte Tag { get; init; }

            public required ReadOnlyMemory<byte> Payload { get; init; }


            /// <summary>Gets a one-line view of the tag, length and first payload bytes for the debugger.</summary>
            private string DebuggerDisplay => $"TLV Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, C={Text ?? BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 16)].ToArray()).Replace('-', ' ')}";

            /// <summary>Gets the payload as ASCII text when every byte is printable; otherwise, null.</summary>
            public string? Text
            {
                get
                {
                    var bytes = Payload.Span;
                    if (bytes.IsEmpty)
                        return null;
                    foreach (var b in bytes)
                        if (b < 0x20 || b >= 0x7f)
                            return null;
                    return Encoding.UTF8.GetString(bytes); // to be proven: is ASCII the right encoding? A better candidate would be UTF8
                }
            }
            /// <inheritdoc/>
            /// <remarks>For a plain record the end is the end of the payload. A record whose length byte does not count
            /// its payload exactly overrides this, see <see cref="ParentRecord.NextOffset"/>.</remarks>
            public virtual int NextOffset => Offset + 2 + Payload.Length;

            /// <summary>
            /// Dumps the content to the specified writer for debugging and for the AI.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public virtual void Dump(TextWriter writer)
            {
                writer.Write($"{Offset:X8}: TLV Tag={Tag:X2} Content={BitConverter.ToString(Payload.Span[..Payload.Length].ToArray()).Replace('-', ' ')}");

                if (Text is not null)
                    writer.Write($" (\"{Text}\")");
                writer.WriteLine();
            }
        }

        /// <summary>A region that could not be interpreted as candidate value records.</summary>
        /// <param name="Offset">The byte offset from the beginning of the file.</param>
        /// <param name="Length">The length in bytes.</param>
        /// <param name="Payload">The bytes following the tag and length.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public record UnknownRegionRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : IRecord
        {
            /// <summary>Gets a one-line view of the length and first payload bytes for the debugger.</summary>
            private string DebuggerDisplay => $"{this.GetType().Name} Offs={Offset:X}, L={Length:X}, C={BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 8)].ToArray()).Replace('-', ' ')}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public virtual void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: {this.GetType().Name} {BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");

                if (Payload.Length > 16)
                {
                    for (int i = 16; i < Payload.Length; i += 16)
                    {
                        var length = Math.Min(16, Payload.Length - i);
                        writer.WriteLine($"          {Offset + i:X8}: {BitConverter.ToString(Payload.Span.Slice(i, length).ToArray()).Replace('-', ' ')}");
                    }
                }
            }
        }

        public record Separator000ARecord : UnknownRegionRecord
        {
            public Separator000ARecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : base(Offset, Length, Payload)
            {
            }
        }

        public record ZeroBytesFillerRecord : UnknownRegionRecord
        {
            public ZeroBytesFillerRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : base(Offset, Length, Payload)
            {
            }
        }

        /// <summary>The type of the items stored in a value block.</summary>
        public enum ValueBlockItemType
        {
            /// <summary>The type could not be read from the dataset descriptor.</summary>
            Unknown,

            /// <summary>A length prefixed UTF-8 string.</summary>
            Text,

            /// <summary>A string that can hold a number, a date or a plain text.</summary>
            TextNumeric,

            /// <summary>A 4 byte floating point number.</summary>
            Single,

            /// <summary>An 8 byte floating point number.</summary>
            Double,

            /// <summary>A complex number of 16 bytes.</summary>
            Complex,
            Int32,
            UInt32,
            Int16,
            UInt16,
            SByte,
            Byte
        }

        /// <summary>
        /// The type of the items of a value block as it is announced by the dataset descriptor in front of the envelope.
        /// </summary>
        /// <param name="ItemType">The type of the items.</param>
        /// <param name="BaseType">The base type of the dataset, -1 when the descriptor does not announce one.</param>
        /// <param name="SubType">The sub type of the dataset.</param>
        /// <param name="ElementWidth">The width of an element in bytes.</param>
        /// <param name="IsUnsigned">Whether the dataset holds an unsigned integer type.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record ValueBlockItemDescriptor(ValueBlockItemType ItemType, int BaseType, int SubType, int ElementWidth, bool IsUnsigned)
        {
            private string DebuggerDisplay => $"Items={ItemType}, Base={BaseType:X2}, Sub={SubType:X2}, Width={ElementWidth:X2}, Unsigned={IsUnsigned}, Populated={PopulatedExtent}";

            /// <summary>The descriptor of a dataset whose type could not be read.</summary>
            public static ValueBlockItemDescriptor Unknown { get; } = new(ValueBlockItemType.Unknown, -1, -1, 0, false);

            /// <summary>Gets the number of rows the dataset announces as populated, or -1 when it carries no such marker.</summary>
            /// <remarks>
            /// The value block of a numeric dataset always covers every row the sheet provides, so the rows behind the
            /// populated extent are stored as zero. Only the marker record <c>84</c> in front of the element width record
            /// tells where the populated rows end.
            /// </remarks>
            public int PopulatedExtent { get; init; } = -1;
        }

        /// <summary>
        /// A value block, i.e. the data of a dataset, with a proven boundary.
        /// </summary>
        /// <remarks>
        /// The boundary is proven either by the byte count the envelope of the block announces or - when the envelope
        /// holds the filler <c>0x2222222222222222</c> instead - by walking the items of the block, see
        /// <see cref="WalkValueBlockItems"/>. The record starts at the 0x0A byte that introduces the block, so that the
        /// record list stays an exact partition of the body.
        /// </remarks>
        /// <param name="Offset">The offset of the introducing 0x0A byte from the beginning of the file.</param>
        /// <param name="Length">The length of the block including the introducing 0x0A byte.</param>
        /// <param name="Payload">The bytes of the block including the introducing 0x0A byte.</param>
        /// <param name="Item">The type of the items stored in the block.</param>
        /// <param name="ItemCount">The number of items stored in the block.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record ValueBlockRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload, ValueBlockItemDescriptor Item, uint ItemCount) : IRecord
        {
            /// <summary>Gets a one-line view of the item type and the item count for the debugger.</summary>
            private string DebuggerDisplay => $"VALUEBLOCK Offs={Offset:X}, L={Length:X}, Items={Item.ItemType}, Count={ItemCount}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: VALUEBLOCK Items={Item.ItemType} Count={ItemCount} Length={Length:X} Content={BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");
            }
        }

        public record ProjectHeaderRecord : UnknownRegionRecord
        {
            public ProjectHeaderRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : base(Offset, Length, Payload)
            {
            }
        }

        public record ImageTableOffsetRecord : UnknownRegionRecord
        {
            public ImageTableOffsetRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : base(Offset, Length, Payload)
            {
            }
        }

        /// <summary>
        /// The index that lists the preview images of the project.
        /// </summary>
        /// <remarks>
        /// The record holds the whole table: the 16 byte header with the number of images and the byte count of the
        /// entries, followed by one 16 byte entry per image. The images themselves do not stand inside the table; they
        /// are reported as <see cref="PngRecord"/>.
        /// </remarks>
        /// <param name="Offset">The offset of the table from the beginning of the file.</param>
        /// <param name="Length">The length of the table including its header.</param>
        /// <param name="Payload">The bytes of the table including its header.</param>
        /// <param name="ImageCount">The number of images the table lists.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record ImageTableRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload, int ImageCount) : IRecord
        {
            /// <summary>Gets a one-line view of the image count and the length for the debugger.</summary>
            private string DebuggerDisplay => $"IMGTBL Offs={Offset:X}, L={Length:X}, Images={ImageCount}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: IMGTBL Images={ImageCount} Length={Length:X} Content={BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");
            }
        }

        /// <summary>
        /// A PNG image stored in the project, located by an entry of the image table.
        /// </summary>
        /// <remarks>
        /// The payload is a complete PNG image from its signature to the end of its IEND chunk, so it can be written
        /// to a file as it is.
        /// </remarks>
        /// <param name="Offset">The offset of the PNG signature from the beginning of the file.</param>
        /// <param name="Payload">The bytes of the complete PNG image.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record PngRecord(int Offset, ReadOnlyMemory<byte> Payload) : IRecord
        {
            /// <summary>Gets a one-line view of the length of the image for the debugger.</summary>
            private string DebuggerDisplay => $"PNG Offs={Offset:X}, L={Payload.Length:X}";

            /// <summary>Gets the length of the image in bytes.</summary>
            public int Length => Payload.Length;

            /// <inheritdoc/>
            public int NextOffset => Offset + Payload.Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: PNG Length={Payload.Length:X} Content={BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");
            }
        }



        /// <summary>
        /// Represents a record whose length is stored as a 32-bit integer. The record has the shape <int32-length> 0x0A <c>length</c> x bytes 0x0A.
        /// The exception in the shape is when the length is 0, in which case the record is just 0x00 0x00 0x00 0x00 0x0A, without the trailing 0x0A. 
        /// </summary>
        public record Int32LengthRecord : IRecord
        {
            public int Offset { get; init; }

            public int Length { get; init; }

            public ReadOnlyMemory<byte> Payload { get; init; }

            /// <summary>Gets a one-line view of the length and first payload bytes for the debugger.</summary>
            private string DebuggerDisplay => $"ILB Offs={Offset:X}, L={Length:X}, C={BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 8)].ToArray()).Replace('-', ' ')}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public virtual void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: {this.GetType().Name} {BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");

                if (Payload.Length > 16)
                {
                    for (int i = 16; i < Payload.Length; i += 16)
                    {
                        var length = Math.Min(16, Payload.Length - i);
                        writer.WriteLine($"          {Offset + i:X8}: {BitConverter.ToString(Payload.Span.Slice(i, length).ToArray()).Replace('-', ' ')}");
                    }
                }
            }

        }

        /// <summary>
        /// A parent record: a TLV record whose payload is a sub-header followed by a run of child records.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A parent record is a TLV record whose payload is not opaque: the payload is a short sub-header followed by
        /// the bytes of the child records. The child records belong to this record, they are not entries of the record
        /// list the scanner produces. The parent therefore covers the whole span of its content, which keeps that list
        /// an exact partition of the body.
        /// </para>
        /// <para>
        /// A parent record is framed differently from a plain candidate record: its length byte counts one byte more
        /// than its payload, so its content ends at <c>Offset + 1 + DeclaredLength</c> and not at
        /// <c>Offset + 2 + DeclaredLength</c>. Reading such a record with the plain rule therefore shifts the byte
        /// behind the record into the record and hides the start of the following record. That is why
        /// <see cref="NextOffset"/> returns <see cref="ContentEnd"/> instead of the end of a plain record that has the
        /// same length byte.
        /// </para>
        /// <para>
        /// The sub-header is introduced by its own byte count, e.g. <c>03 00 00 01</c> for a three byte sub-header or
        /// <c>01 10</c> for a one byte sub-header; the child records start immediately behind it.
        /// </para>
        /// <para>
        /// The window description is the named form of a parent record and is read by
        /// <see cref="ReadWindowRecord"/> instead: its length byte counts its content exactly.
        /// </para>
        /// </remarks>
        /// <param name="Offset">The byte offset of the tag from the beginning of the file.</param>
        /// <param name="Tag">The tag of the record.</param>
        /// <param name="Payload">The content of the record: the sub-header followed by the bytes of the child records.</param>
        /// <param name="SubHeader">The bytes between the length byte and the first child record; the first byte is the byte count of the sub-header.</param>
        /// <param name="ContentEnd">The offset directly behind the content of the parent record.</param>
        /// <param name="Children">The child records and the byte runs between them, in file order.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public record ParentRecord() : TLVRecord
        {
            public required ReadOnlyMemory<byte> SubHeader { get; init; }

            public required int ContentEnd { get; init; }

            public required IReadOnlyList<IRecord> Children { get; init; }


            /// <summary>Gets a one-line view of the declared length and the child count for the debugger.</summary>
            private string DebuggerDisplay => $"PAR Offs={Offset:X}, Tag={Tag:X2}, L={DeclaredLength:X2}, End={ContentEnd:X}, Children={Children.Count}";

            /// <summary>The length the record declares in its length byte, which is one byte more than the length of its content.</summary>
            public int DeclaredLength => Payload.Length + 1;

            /// <summary>The offset of the first child record, i.e. the offset directly behind the sub-header.</summary>
            public int FirstChildOffset => Offset + 2 + SubHeader.Length;

            /// <inheritdoc/>
            /// <remarks>The length byte of a parent record counts one byte more than its payload, so the record behind
            /// the parent starts at the content end and not at the end of a plain record with the same length byte.</remarks>
            public override int NextOffset => ContentEnd;

            /// <summary>
            /// Dumps the record and, indented below it, its child records to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public override void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: PARENT Tag={Tag:X2} DeclaredLength={DeclaredLength:X2} Content={Offset + 2:X8}..{ContentEnd:X8} SubHeader={BitConverter.ToString(SubHeader.Span[..Math.Min(8, SubHeader.Length)].ToArray()).Replace('-', ' ')} Children={Children.Count}");
                foreach (var child in Children)
                    DumpNested(writer, child, "          ");
            }


            /// <summary>Reads a parent record together with its child records and returns it.</summary>
            /// <param name="allowTrailingUnknownBytes">Whether an unframed remainder is retained as an unknown region.</param>
            public static (int Offset, byte Tag, ReadOnlyMemory<byte> Payload, ReadOnlyMemory<byte> SubHeader, int ContentEnd, List<IRecord> Children) ReadParts(byte[] data, int offset, bool allowTrailingUnknownBytes = false)
            {
                if (!(offset + 2 <= data.Length))
                    throw new InvalidDataException($"The parent TLV record at offset {offset:X} is truncated.");
                var tag = data[offset];
                if (!IsValidTLVTag(tag))
                    throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid tag {tag:X2}.");

                var position = offset + 1;
                if (!TryReadVariableInteger(data, ref position, out var declaredLength))
                    throw new InvalidDataException($"The parent TLV record at offset {offset:X} does not store a valid length.");

                // The content has to hold the sub-header length byte, at least one sub-header byte and one child record.
                if (declaredLength < 4)
                    throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid declared length {declaredLength:X2}.");

                var payloadOffset = position;
                var payloadEndOffset = position - 1 + (int)declaredLength;

                var payload = new ReadOnlyMemory<byte>(data, payloadOffset, payloadEndOffset - payloadOffset);

                var subheader = payload.Slice(0, 0).ToArray();
                var subHeaderLength = data[payloadOffset];

                if (!IsValidTLVTag(subHeaderLength))
                {
                    if (subHeaderLength < 1 || subHeaderLength > declaredLength - 2)
                        throw new InvalidDataException($"The parent TLV record at offset {offset:X} has an invalid sub-header length {subHeaderLength:X2}.");

                    subheader = payload.Slice(0, subHeaderLength + 1).ToArray();
                }

                // Children are parsed within the proven parent boundary. Window descriptions may end in an opaque region,
                // which is retained below instead of being mistaken for a child record.
                List<IRecord> children = new List<IRecord>();
                var startOfChildren = payloadOffset + subheader.Length;
                while (startOfChildren < payloadEndOffset)
                {
                    if (data[startOfChildren] == 0xC0 && data[startOfChildren + 1] == 0xFF) // is this a 0xC0 0xFF marker or placeholder?
                    {
                        // TODO: find out if 0xC0 0xFF is either a marker or a placeholder
                        // for now we just skip it and continue with the next child record
                        children.Add(new UnknownRegionRecord(startOfChildren, 2, new ReadOnlyMemory<byte>(data, startOfChildren, 2)));
                        startOfChildren += 2;
                        continue;
                    }

                    if (!IsValidTLVTag(data[startOfChildren]))
                        break;

                    var child = CreateTLVRecord(data, startOfChildren, byte.MaxValue);
                    if (child.NextOffset > payloadEndOffset)
                    {
                        if (allowTrailingUnknownBytes)
                            break;
                        throw new InvalidDataException($"The child TLV record at offset {child.Offset:X} of the parent TLV record at offset {offset:X} reaches behind the parent record.");
                    }

                    children.Add(child);
                    startOfChildren = child.NextOffset;
                }
                if (startOfChildren < payloadEndOffset)
                {
                    var tail = new UnknownRegionRecord(startOfChildren, payloadEndOffset - startOfChildren, new ReadOnlyMemory<byte>(data, startOfChildren, payloadEndOffset - startOfChildren));
                    children.Add(tail);
                }

                return (offset, tag, payload, subheader, payloadEndOffset, children);
            }

            public static ParentRecord Read(byte[] data, int offset)
            {
                var (offs, tag, payload, subheader, contentEnd, children) = ReadParts(data, offset);
                return new ParentRecord
                {
                    Offset = offs,
                    Tag = tag,
                    Payload = payload,
                    SubHeader = subheader,
                    ContentEnd = contentEnd,
                    Children = children
                };
            }
        }

        /// <summary>
        /// The description of a window: the named form of a parent record, whose payload is a name field, a run of child
        /// records and a trailing block.
        /// </summary>
        /// <remarks>
        /// <para>
        /// In contrast to a parent record, the length byte of a window description counts its content exactly, so its
        /// content ends at <c>Offset + 2 + Payload.Length</c>. Its payload is the name field <c>&lt;field length&gt; 00 00
        /// &lt;name&gt;</c>, then the child records, then the trailing block that begins where the child records end and
        /// that carries e.g. the marker of the long name of the window. The trailing block closes with the record
        /// <c>&lt;0x8B|0x9B&gt; 04 FF 7F 00 00</c>, and the long name and comment of the window stand in the block
        /// directly behind the description.
        /// </para>
        /// <para>
        /// The child records are nested: they are held by <see cref="Children"/> and are not entries of the record list,
        /// so that the list stays an exact partition of the body.
        /// </para>
        /// </remarks>
        /// <param name="Offset">The byte offset of the tag from the beginning of the file.</param>
        /// <param name="Tag">The tag of the record.</param>
        /// <param name="Payload">The content of the record: the name field, the child records and the trailing block.</param>
        /// <param name="Name">The window name taken from the name field of the payload.</param>
        /// <param name="Children">The child records of the payload in file order.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public record WindowRecord() : ParentRecord
        {
            public required string Name { get; init; }

            /// <summary>Gets a one-line view of the window name and child count for the debugger.</summary>
            private string DebuggerDisplay => $"WIN Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, Name={Name}, Children={Children.Count}";

            /// <summary>
            /// Dumps the record and, indented below it, its child records to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public override void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: WINDOW Tag={Tag:X2} Length={Payload.Length:X2} Name=\"{Name}\" Children={Children.Count}");
                foreach (var child in Children)
                    DumpNested(writer, child, "          ");
            }

            public static WindowRecord Read(byte[] data, int offset)
            {
                var parts = ReadParts(data, offset, allowTrailingUnknownBytes: true);

                var nameField = parts.SubHeader;

                if (nameField.Length < 4 || nameField.Span[1] != 0x00 || nameField.Span[2] != 0x00)
                    throw new InvalidDataException($"The window record at offset {offset:X} has an invalid name field.");

                var nameLength = nameField.Span[0];

                // it seems that the subheader contains leading zeros, so we skip them
                int nameStart;
                for (nameStart = 1; nameStart < nameField.Length && nameField.Span[nameStart] == 0; nameStart++)
                {
                }

                var name = Encoding.ASCII.GetString(nameField.Slice(nameStart, nameField.Length - nameStart).Span);

                return new WindowRecord
                {
                    Offset = parts.Offset,
                    Tag = parts.Tag,
                    Payload = parts.Payload,
                    SubHeader = parts.SubHeader,
                    ContentEnd = parts.ContentEnd,
                    Children = parts.Children,
                    Name = name
                };
            }
        }

        /// <summary>
        /// Record that is defined by a preceding integer of variable length that designates the number of bytes of the following block, and
        /// a 0x0A after the block
        /// </summary>

        public record VariableLengthPrefixedRecord : UnknownRegionRecord
        {
            private int _numberOfLengthBytes;

            private VariableLengthPrefixedRecord(int offset, int length, ReadOnlyMemory<byte> payload, int numberOfLengthBytes) : base(offset, length, payload)
            {
                _numberOfLengthBytes = numberOfLengthBytes;
            }

            public static (VariableLengthPrefixedRecord record, int nextOffset) Read(byte[] data, int offset)
            {
                int position = offset;
                if (!TryReadVariableInteger(data, ref position, out var length))
                    throw new InvalidDataException($"The variable run length record at offset {offset:X} has no valid byte count.");
                int numberOfLengthBytes = position - offset;

                if (!(position + length <= data.Length))
                    throw new InvalidDataException($"The variable run length record at offset {offset:X} reaches behind the end of the file.");

                if (length == 0)
                {
                    // if the length is 0, we do not expect a 0x0A after the block
                    return (new VariableLengthPrefixedRecord(offset, 1, new ReadOnlyMemory<byte>(data, offset, 1), 1), offset + 1);
                }
                else
                {

                    if (!(data[position + length] == 0x0A))
                        throw new InvalidDataException($"The variable run length record at offset {offset:X} is not closed by 0A.");
                    return (new VariableLengthPrefixedRecord(offset, (int)(position - offset + length + 1), new ReadOnlyMemory<byte>(data, offset, (int)(position - offset + length + 1)), numberOfLengthBytes), position + (int)length + 1);
                }
            }

            /// <summary>
            /// Gets the text that is represented by the bytes of the record, excluding the length prefix and the closing 0x0A.
            /// </summary>

            public string Text
            {
                get
                {
                    if (Payload.Span.Length <= _numberOfLengthBytes)
                        return string.Empty;

                    var bytes = Payload.Span.Slice(_numberOfLengthBytes, Payload.Span.Length - _numberOfLengthBytes - 1);
                    var idx = bytes.IndexOf((byte)0);

                    if (idx >= 0)
                        return Encoding.UTF8.GetString(bytes.Slice(0, idx));
                    else
                        return Encoding.UTF8.GetString(bytes);
                }
            }


            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public override void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: {this.GetType().Name} {BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");

                if (Payload.Length > 16)
                {
                    for (int i = 16; i < Payload.Length; i += 16)
                    {
                        var length = Math.Min(16, Payload.Length - i);
                        writer.WriteLine($"          {Offset + i:X8}: {BitConverter.ToString(Payload.Span.Slice(i, length).ToArray()).Replace('-', ' ')}");
                    }
                }
            }
        }


        /// <summary>
        /// An entry of a notes window in the note and folder section.
        /// </summary>
        /// <remarks>
        /// The payload of the record is the whole entry: the description, the name record, the text and the block that
        /// closes the entry, so that the record list stays an exact partition of the body.
        /// </remarks>
        /// <param name="Offset">The byte offset of the tag of the description from the beginning of the file.</param>
        /// <param name="Tag">The tag of the description.</param>
        /// <param name="Payload">The bytes of the whole entry.</param>
        /// <param name="Name">The name of the notes window.</param>
        /// <param name="Text">The text of the notes window.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record NoteRecord(int Offset, byte Tag, ReadOnlyMemory<byte> Payload, string Name, string Text) : IRecord
        {
            /// <summary>Gets a one-line view of the notes name for the debugger.</summary>
            private string DebuggerDisplay => $"NOTE Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, Name={Name}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Payload.Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: NOTE Tag={Tag:X2} Length={Payload.Length:X2} Name=\"{Name}\" Text=\"{Text}\"");
            }
        }

        /// <summary>
        /// The entry of the project in the results log, the last entry of the note and folder section.
        /// </summary>
        /// <remarks>
        /// The payload of the record is the whole entry: the description, the name and the text.
        /// </remarks>
        /// <param name="Offset">The byte offset of the tag of the description from the beginning of the file.</param>
        /// <param name="Tag">The tag of the description.</param>
        /// <param name="Payload">The bytes of the whole entry.</param>
        /// <param name="Name">The name of the entry, which is <c>ResultsLog</c> in every project of the fixture corpus.</param>
        /// <param name="Text">The text of the entry, which is empty in every project of the fixture corpus.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record ResultsLogRecord(int Offset, byte Tag, ReadOnlyMemory<byte> Payload, string Name, string Text) : IRecord
        {
            /// <summary>Gets a one-line view of the entry name for the debugger.</summary>
            private string DebuggerDisplay => $"RESULTSLOG Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, Name={Name}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Payload.Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: RESULTSLOG Tag={Tag:X2} Length={Payload.Length:X2} Name=\"{Name}\" Text=\"{Text}\"");
            }
        }

        /// <summary>
        /// The bytes that close the note and folder section.
        /// </summary>
        /// <param name="Offset">The byte offset from the beginning of the file.</param>
        /// <param name="Length">The length in bytes.</param>
        /// <param name="Payload">The bytes of the terminator.</param>
        public record NoteSectionTerminatorRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload) : UnknownRegionRecord(Offset, Length, Payload);

        /// <summary>
        /// The project tree: the block that names the folders of the project and the books, matrices, graphs and notes
        /// they hold, and therefore the place where the sheet names of the project are declared.
        /// </summary>
        /// <remarks>
        /// The record starts at the byte count of the block. Like the length byte of a <see cref="ParentRecord"/>, that
        /// byte count counts one byte more than the run behind it, so the block ends at <c>Offset + 1 + DeclaredLength</c>.
        /// The entries of the block are not read yet, so its bytes are kept as the payload of the record.
        /// </remarks>
        /// <param name="Offset">The byte offset of the byte count from the beginning of the file.</param>
        /// <param name="Length">The length in bytes of the block, including its byte count.</param>
        /// <param name="Payload">The bytes of the block.</param>
        /// <param name="DeclaredLength">The byte count the block announces for itself.</param>
        [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
        public sealed record ProjectTreeRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload, int DeclaredLength) : IRecord
        {
            /// <summary>Gets a one-line view of the announced length for the debugger.</summary>
            private string DebuggerDisplay => $"TREE Offs={Offset:X}, L={Length:X}, Declared={DeclaredLength:X}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: PROJECTTREE DeclaredLength={DeclaredLength:X} Content={Offset + 5:X8}..{NextOffset:X8}");
            }
        }

        /// <summary>Dumps a record nested inside another record, shifting every line of its output by the given indent.</summary>
        private static void DumpNested(TextWriter writer, IRecord record, string indent)
        {
            var nested = new StringWriter();
            record.Dump(nested);
            foreach (var line in nested.ToString().Split('\n'))
            {
                var text = line.TrimEnd('\r');
                if (text.Length > 0)
                    writer.WriteLine(indent + text);
            }
        }

        #endregion
    }
}
