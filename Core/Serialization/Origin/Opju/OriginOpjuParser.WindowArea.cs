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
using System.IO;
using System.Linq;
using System.Text;

namespace Altaxo.Serialization.Origin.Opju
{
    /// <summary>
    /// The part of <see cref="OriginOpjuParser"/> that reads the area behind a window description, the notes of a
    /// project and the project tree, and that transfers their content into the object model.
    /// </summary>
    /// <remarks>
    /// Everything in here is read linearly: every block is framed either by the byte count it carries itself or by the
    /// record it belongs to. Nothing is searched for, and a byte run that does not have the expected shape makes the
    /// parser throw instead of being skipped.
    /// </remarks>
    public partial class OriginOpjuParser
    {
        /// <summary>The marker that introduces the entries of a folder in the project tree.</summary>
        static ReadOnlySpan<byte> FolderEntriesMarker => new byte[] { 0x04, 0xa1, 0x01, 0x64, 0x80, 0x0a, 0x02, 0x75, 0x62, 0x0a };

        /// <summary>The marker that closes the description of a folder in the project tree.</summary>
        static ReadOnlySpan<byte> FolderDescriptionMarker => new byte[] { 0x0a, 0x04, 0x07, 0x01, 0x47, 0xc0, 0x11, 0x01, 0x01, 0x9c, 0x0a };

        /// <summary>The trailer that closes the name record of a worksheet sheet.</summary>
        static ReadOnlySpan<byte> SheetNameTrailer => new byte[] { 0x0a, 0x00, 0x10, 0x01 };

        /// <summary>The trailer that closes the name record of a matrix sheet.</summary>
        static ReadOnlySpan<byte> MatrixSheetNameTrailer => new byte[] { 0x0a, 0x00 };

        /// <summary>The sub header every worksheet sheet description carries in front of its child records.</summary>
        static ReadOnlySpan<byte> SheetDescriptionSubHeader => new byte[] { 0x03, 0x00, 0x00, 0x5e };

        /// <summary>The sub header every matrix sheet description carries in front of its child records.</summary>
        static ReadOnlySpan<byte> MatrixSheetDescriptionSubHeader => new byte[] { 0x03, 0x00, 0x00, 0xde };

        /// <summary>The sequence that closes the page section of a worksheet; the designations of the columns follow it.</summary>
        static ReadOnlySpan<byte> PageSectionTrailer => new byte[] {
            0xff, 0xab, 0x11, 0x02, 0xf7, 0x01, 0x0f, 0x01, 0x00, 0x07, 0x42,
            0xff, 0xff, 0xff, 0xff, 0x0a, 0x00, 0x21, 0x01, 0xff, 0x01, 0x00,
            0x2f, 0x01, 0x00, 0x01, 0x00, 0x39, 0x50 };

        /// <summary>The marker that closes the metadata of a column designation.</summary>
        static ReadOnlySpan<byte> ColumnMetadataEndMarker => new byte[] { 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf };

        /// <summary>Checks the framed nine-byte TextNumeric descriptor and its observed parameter values.</summary>
        static bool IsExtendedTextNumericDescriptor(ReadOnlySpan<byte> payload) =>
            payload.Length == 9 && payload[0] == 0x09 && payload[1] == 0x00 &&
            payload[2] is 0x03 or 0x13 && payload[3] == 0x00 && payload[4] == 0x00 &&
            payload[5] is 0x03 or 0x0b or 0x14 && payload[6] == 0x00 && payload[7] == 0x30 && payload[8] == 0x61;

        /// <summary>Checks the observed nine-byte Date descriptor with its additional format metadata.</summary>
        static bool IsExtendedDateDescriptor(ReadOnlySpan<byte> payload) =>
            payload.Length == 9 && payload[0] == 0x03 && payload[1] == 0x09 &&
            payload[2] is 0x03 or 0x13 && payload[3] == 0x00 && payload[4] == 0x00 &&
            payload[5] == 0x1d && payload[6] == 0x00 && payload[7] == 0x10 && payload[8] == 0x60;

        /// <summary>
        /// One of the runs that close the designations of a sheet. Exactly <see cref="SheetSeparatorRunCount"/> of them
        /// stand behind the last designation, no matter how many columns or how many sheets the worksheet has.
        /// </summary>
        static ReadOnlySpan<byte> SheetSeparatorRun => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0a };

        /// <summary>The number of <see cref="SheetSeparatorRun"/> runs behind the designations of a sheet.</summary>
        const int SheetSeparatorRunCount = 5;

        /// <summary>
        /// The run that closes the last sheet of a worksheet. Behind it stands the description of the preview image of
        /// the window, which is not decoded.
        /// </summary>
        static ReadOnlySpan<byte> SheetSectionTerminator => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0a };

        /// <summary>
        /// Reads the area between a window description and the preview image that closes the window: the long name and
        /// the comment of the window, the further length prefixed blocks of the window and - for a worksheet - the
        /// description of its sheet together with the name of that sheet.
        /// </summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="window">The description of the window whose area is read.</param>
        /// <param name="areaEnd">The offset of the preview image that closes the area.</param>
        /// <remarks>
        /// <para>
        /// The area starts directly behind the description and holds length prefixed blocks first: the block with the long
        /// name and the comment of the window, and behind it the blocks that hold the storage, script, history, organizer
        /// and page descriptions of the window. Every one of those blocks is framed by its own byte count and closed by a
        /// single <c>0A</c> byte, so the run of blocks is followed without any search.
        /// </para>
        /// <para>
        /// A window without long name and comment has no text block at all: a single <c>00</c> byte - the byte count 0 -
        /// stands in its place, and since there is no text there is no closing <c>0A</c> byte either. The 14 occurrences
        /// of that byte in the fixture corpus are all followed by the byte count of the next block.
        /// </para>
        /// <para>
        /// The byte count of a block never reaches the tag range of a record, so the first byte that is a record tag ends
        /// the run of blocks. For a worksheet that record is the description of the sheet, which is a parent record: its
        /// byte count counts its payload exactly, so the sheet name record stands directly behind it. The name record
        /// carries the tag <c>0xA4</c> or <c>0xA6</c>, the byte count of the name, the name itself and the trailer
        /// <c>0A 00 10 01</c>.
        /// </para>
        /// <para>
        /// The number of the sheet is not stored in the name record but in the children of the sheet description: the
        /// ordinal marker <c>84 01 07</c> names the first sheet, and the ordinal marker <c>80 01 07</c> names the sheet
        /// behind the one whose ordinal stands in the record <c>80 01 &lt;ordinal&gt;</c> directly in front of it.
        /// </para>
        /// <para>
        /// A worksheet holds more than one sheet. The description of the next sheet follows the designations of the
        /// previous one directly, so the sheets are read one after another until the tail of the last sheet is reached;
        /// see <see cref="SkipSheetSeparatorRuns"/> for the tail and its break criterion.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">A block of the area is truncated or does not have the described shape,
        /// the sheet description of a worksheet is not followed by its name record, or the tail of a sheet does not have
        /// the described shape.</exception>
        void ReadWindowArea(byte[] data, WindowRecord window, int areaEnd)
        {
            var position = window.NextOffset;

            // The first block holds the long name and the comment of the window, separated by a carriage return and a line feed.
            // A window that has neither a long name nor a comment carries a single 00 byte instead of that block, and that
            // byte is not closed by a 0A byte - the block behind it follows directly.

            var (variableLengthPrefixedRecord, nextOffset) = VariableLengthPrefixedRecord.Read(data, position);
            _records.Add(variableLengthPrefixedRecord);
            position = nextOffset;

            (variableLengthPrefixedRecord, nextOffset) = VariableLengthPrefixedRecord.Read(data, position);
            _records.Add(variableLengthPrefixedRecord);
            ApplyWindowLongNameAndComment(window, variableLengthPrefixedRecord.Text);
            position = nextOffset;

            // The further blocks of the window follow until a byte appears that can only be the tag of a record.
            while (position < areaEnd && !IsValidTLVTag(data[position]))
            {
                (variableLengthPrefixedRecord, nextOffset) = VariableLengthPrefixedRecord.Read(data, position);
                _records.Add(variableLengthPrefixedRecord);
                position = nextOffset;
            }

            var kind = ReadWindowKind(window);
            if (kind is not (WindowKind.Worksheet or WindowKind.Matrix))
                return;

            if (!(position < areaEnd && data[position] == 0x80))
                throw new InvalidDataException($"The area of the {WindowKindName(kind)} window \"{window.Name}\" at offset {window.Offset:X} is not followed by the description of its sheet, but by {(position < areaEnd ? data[position].ToString("X2") : "the end of the file")}.");

            // var tlvRecord = ReadTLVRecord(data, position);

            // The description of a matrix sheet is framed exactly like the one of a worksheet sheet; only the sub header
            // and the tag of the eight byte identifier record differ.
            bool isWorksheet = kind == WindowKind.Worksheet;
            var sheet = ReadSheetDescription(data, position, areaEnd, window,
                isWorksheet ? SheetDescriptionSubHeader : MatrixSheetDescriptionSubHeader,
                isWorksheet ? (byte)0x88 : (byte)0x90, out int sheetNumber, out int columnCount);
            _records.Add(new SheetNameRecord(sheet.Offset, sheet.NextOffset - sheet.Offset,
                new ReadOnlyMemory<byte>(data, sheet.Offset, sheet.NextOffset - sheet.Offset), window.Name, sheetNumber, columnCount, sheet.Name));

            if (!isWorksheet)
            {
                ApplyMatrixSheetName(window, sheetNumber, columnCount, sheet.Name);
                ApplyMatrixCoordinates(data, sheet.NextOffset, areaEnd, window, sheetNumber);
                return;
            }

            ApplySheetName(window, sheetNumber, columnCount, sheet.Name);

            // A worksheet can hold any number of sheets. Every sheet is closed by the tail described in
            // SkipSheetSeparatorRuns, and that tail is what tells whether another sheet follows.
            for (; ; )
            {
                var behindDesignations = ReadColumnDesignations(data, window, areaEnd, sheet.NextOffset, sheetNumber, columnCount);

                // A sheet without columns is not followed by the tail of a sheet with columns but by a structure that is
                // not decoded yet, so the run of sheets is not continued there.
                if (columnCount == 0)
                    return;

                var nextSheetOffset = SkipSheetSeparatorRuns(data, behindDesignations, areaEnd, window, sheetNumber);
                if (nextSheetOffset < 0)
                    return;

                sheet = ReadSheetDescription(data, nextSheetOffset, areaEnd, window, SheetDescriptionSubHeader, 0x88, out sheetNumber, out columnCount);
                _records.Add(new SheetNameRecord(sheet.Offset, sheet.NextOffset - sheet.Offset,
                    new ReadOnlyMemory<byte>(data, sheet.Offset, sheet.NextOffset - sheet.Offset), window.Name, sheetNumber, columnCount, sheet.Name));
                ApplySheetName(window, sheetNumber, columnCount, sheet.Name);
            }
        }

        /// <summary>
        /// Skips the fixed tail that closes the designations of a sheet and returns the offset of the description of the
        /// next sheet, or -1 when the sheet is the last one of the window.
        /// </summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">The offset directly behind the last column designation of the sheet.</param>
        /// <param name="areaEnd">The offset of the preview image that closes the area of the window.</param>
        /// <param name="window">The description of the worksheet window.</param>
        /// <param name="sheetNumber">The one-based number of the sheet whose tail is read, used for the error message.</param>
        /// <remarks>
        /// <para>
        /// Behind the last designation of a sheet stand exactly <see cref="SheetSeparatorRunCount"/> runs of
        /// <c>00 00 00 00 00 0A</c>. Their number does not depend on the number of columns of the sheet or on the number
        /// of sheets of the window, so they are a fixed part of the sheet and not something that has to be counted.
        /// </para>
        /// <para>
        /// The byte run that follows those separator runs is the break criterion of the section. Either a single <c>00</c>
        /// byte and directly behind it the tag <c>80</c> of the description of the next sheet follow, or the sheet is the
        /// last one of the window and the run is closed by <see cref="SheetSectionTerminator"/>; behind that terminator
        /// stands the description of the preview image of the window, which is not decoded. Since a record tag is never
        /// <c>00</c>, a <c>00</c> at that position can only be padding, which makes the two cases unambiguous.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The separator runs, the tag of the next sheet description or the
        /// terminator of the last sheet are not where they have to be.</exception>
        int SkipSheetSeparatorRuns(byte[] data, int position, int areaEnd, WindowRecord window, int sheetNumber)
        {
            for (int run = 0; run < SheetSeparatorRunCount; ++run)
            {
                if (position + SheetSeparatorRun.Length > areaEnd ||
                    !data.AsSpan(position, SheetSeparatorRun.Length).SequenceEqual(SheetSeparatorRun))
                    throw new InvalidDataException($"The designations of sheet {sheetNumber} of the worksheet window \"{window.Name}\" at offset {window.Offset:X} are not closed by {SheetSeparatorRunCount} runs of {BitConverter.ToString(SheetSeparatorRun.ToArray()).Replace('-', ' ')}; run {run + 1} is missing at offset {position:X}.");

                position += SheetSeparatorRun.Length;
            }

            if (position + 1 < areaEnd && data[position] == 0x00 && data[position + 1] == 0x80)
                return position + 1;

            if (position + SheetSectionTerminator.Length > areaEnd ||
                !data.AsSpan(position, SheetSectionTerminator.Length).SequenceEqual(SheetSectionTerminator))
                throw new InvalidDataException($"Sheet {sheetNumber} of the worksheet window \"{window.Name}\" at offset {window.Offset:X} is neither followed by the description of another sheet nor closed by {BitConverter.ToString(SheetSectionTerminator.ToArray()).Replace('-', ' ')} at offset {position:X}.");

            return -1;
        }

        /// <summary>Returns a readable name of the window kind for the exception messages.</summary>
        static string WindowKindName(WindowKind kind) =>
            kind switch
            {
                WindowKind.Worksheet => "worksheet",
                WindowKind.Matrix => "matrix",
                WindowKind.Graph => "graph",
                _ => "unknown"
            };

        /// <summary>Reads the designations of the columns of a sheet and applies them to the columns of the object model.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="window">The description of the worksheet window.</param>
        /// <param name="areaEnd">The offset of the preview image that closes the area of the window.</param>
        /// <param name="areaPosition">The offset directly behind the name record of the sheet.</param>
        /// <param name="sheetNumber">The one-based number of the sheet.</param>
        /// <param name="columnCount">The number of columns the sheet announces.</param>
        /// <returns>The offset directly behind the last column designation, or <paramref name="areaPosition"/> when the
        /// sheet has no columns.</returns>
        /// <remarks>
        /// <para>
        /// Behind the name record of the sheet comes the page section of the worksheet, which is not decoded yet. It is
        /// bounded by its closing sequence <see cref="PageSectionTrailer"/>, behind which follow thirteen zero bytes and a
        /// single <c>0A</c>. The designations of the columns start there and follow one another without any gap, so the
        /// number of columns the sheet announces is the break criterion of the section.
        /// </para>
        /// <para>
        /// A designation is a parent record: its byte count counts one byte more than its content, and the byte behind the
        /// content is the tag of the long name field, which therefore belongs to the designation although it stands outside
        /// the byte count. The content begins with a seven byte header <c>01 10 80 03 ordinal 00 flag</c> for a populated
        /// column or an eight byte header <c>07 10 01 00 00 ordinal 00 flag</c> for an empty one; observed flags are
        /// <c>03</c>, <c>09</c>, <c>0B</c>, <c>89</c> and <c>8B</c>, and the ordinal counts worksheet columns of the file.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The page section is not closed where the sheet has columns, or a designation
        /// does not have the described shape.</exception>
        int ReadColumnDesignations(byte[] data, WindowRecord window, int areaEnd, int areaPosition, int sheetNumber, int columnCount)
        {
            if (columnCount == 0)
                return areaPosition;

            var trailer = IndexOf(data, PageSectionTrailer, areaPosition, areaEnd);
            if (trailer < 0)
                throw new InvalidDataException($"The page section of the worksheet window \"{window.Name}\" behind the sheet name at offset {areaPosition:X} is not closed by {BitConverter.ToString(PageSectionTrailer.ToArray()).Replace('-', ' ')} before the preview image at offset {areaEnd:X}.");

            var position = trailer + PageSectionTrailer.Length;
            for (int zero = 0; zero < 13; ++zero)
                if (data[position + zero] != 0x00)
                    throw new InvalidDataException($"The page section of the worksheet window \"{window.Name}\" at offset {trailer:X} is not followed by thirteen zero bytes.");

            position += 13;
            if (data[position] != 0x0a)
                throw new InvalidDataException($"The page section of the worksheet window \"{window.Name}\" at offset {trailer:X} is not closed by 0A behind its zero bytes.");

            ++position;

            var designations = new List<ColumnDesignation>(columnCount);
            for (int column = 0; column < columnCount; ++column)
                designations.Add(ReadColumnDesignation(data, ref position, areaEnd, window, column + 1));

            ApplyColumnDesignations(window, sheetNumber, designations);
            return position;
        }

        /// <summary>Reads one column designation and returns it.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="position">On input the offset of the designation record, on output the offset of the next one.</param>
        /// <param name="areaEnd">The offset of the preview image that closes the area of the window.</param>
        /// <param name="window">The description of the worksheet window.</param>
        /// <param name="expectedOrdinal">The one-based position of the designation within the run, used for the error message.</param>
        /// <remarks>
        /// The content of the designation is a run of child records. The first child is either the row count record
        /// <c>81 length count</c>, whose payload is the number of rows of the column as a little-endian integer, or the name
        /// record itself. The name record therefore stands at a fixed position: directly behind the header, or directly behind
        /// the row count record. Its tag is one of <c>81</c>, <c>82</c>, <c>83</c>, <c>87</c> or <c>88</c>, and its payload is
        /// one byte with the name of the column or two bytes with the plot role in front of the name. Because a one byte
        /// payload of a row count record and that of a name record cannot be told apart by their tag and length alone, the
        /// position decides which of both it is. Behind the name record follow the descriptor record, which announces the
        /// value type, and the format records of the column.
        /// </remarks>
        /// <exception cref="InvalidDataException">The record, its header, its row count record, its name record, its descriptor
        /// or its long name field does not have the described shape.</exception>
        static ColumnDesignation ReadColumnDesignation(byte[] data, ref int position, int areaEnd, WindowRecord window, int expectedOrdinal)
        {
            if (!(position + 3 < areaEnd && data[position] == 0x80))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {position:X} does not start with the record tag 80.");

            int contentLength = data[position + 1];
            var contentStart = position + 2;
            var contentEnd = position + 1 + contentLength;
            if (!(contentLength >= 9 && contentEnd < areaEnd))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {position:X} has the invalid byte count {contentLength:X2}.");

            // The header announces the column: the ordinal counts all worksheet columns of the file, the flag tells the
            // populated from the empty layout.
            int headerLength;
            if (data[contentStart] == 0x01 && data[contentStart + 1] == 0x10 && data[contentStart + 2] == 0x80 && data[contentStart + 3] == 0x03)
                headerLength = 7;
            else if (data[contentStart] == 0x07 && data[contentStart + 1] == 0x10 && data[contentStart + 2] == 0x01 && data[contentStart + 3] == 0x00 && data[contentStart + 4] == 0x00)
                headerLength = 8;
            else
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {contentStart:X} has neither the header of a populated nor that of an empty column.");

            byte ordinal = data[contentStart + headerLength - 3];
            byte flag = data[contentStart + headerLength - 1];
            if (flag is not (0x03 or 0x09 or 0x0b or 0x89 or 0x8b))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {contentStart + headerLength - 1:X} has the unknown flag {flag:X2}.");

            // The designation may announce the number of rows of the column in front of everything else: the record 0x81
            // holds the count as a little-endian integer of as many bytes as its payload. It is not a name record, and it
            // stands nowhere else than in front of the name record.
            var child = contentStart + headerLength;
            if (!(child + 2 <= contentEnd))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {contentStart:X} is too short to hold its name record.");

            int rowCount = 0;
            if (data[child] == 0x81)
            {
                var countLength = data[child + 1];
                if (!(countLength is >= 1 and <= 4 && child + 2 + countLength <= contentEnd))
                    throw new InvalidDataException($"The row count record of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {child:X} has the invalid payload length {countLength:X2}.");

                for (int byteIndex = 0; byteIndex < countLength; ++byteIndex)
                    rowCount |= data[child + 2 + byteIndex] << (8 * byteIndex);

                child += 2 + countLength;
            }

            // Directly behind the header - or behind the row count - stands the name record. With two payload bytes it
            // carries the plot role and the name of the column, with one payload byte the name alone.
            string columnName;
            byte roleCode;
            byte nameTag = data[child];
            if (!(child + 2 <= contentEnd && nameTag is 0x81 or 0x82 or 0x83 or 0x87 or 0x88 && data[child + 1] is 1 or 2))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {child:X} does not hold a name record behind its header.");

            var nameLength = data[child + 1];
            var nameByte = data[child + 1 + nameLength];
            if (!(nameByte is >= 0x21 and < 0x7f))
                throw new InvalidDataException($"The name record of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {child:X} does not end with a printable column name.");

            roleCode = nameLength == 2 ? data[child + 2] : (byte)0;
            columnName = ((char)nameByte).ToString();
            child += 2 + nameLength;

            // The descriptor follows the name record; the records between them carry the format of the column.
            TLVRecord? descriptor = null;
            ushort widthx10 = 0;

            for (; child < contentEnd;)
            {
                // The six 0xBF bytes close the metadata of the designation; the bytes behind them are not records.
                if (data[child] == 0xbf)
                    break;

                var childLength = data[child + 1];
                if (!(child + 2 + childLength <= contentEnd))
                    throw new InvalidDataException($"The child record at offset {child:X} of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" reaches behind its designation.");

                var tag = data[child];
                var payload = data.AsSpan(child + 2, childLength);

                if (descriptor is null && tag is 0x88 or 0x8a or 0x8b or 0x8d or 0x8f)
                    descriptor = new TLVRecord { Offset = child, Tag = tag, Payload = new ReadOnlyMemory<byte>(data, child + 2, childLength) };

                // The display width is the 8D record that is closed by the six 0xBF bytes; it is stored in tenths of a unit.
                if (tag == 0x8d && (childLength == 1 || childLength == 2) &&
                    data.AsSpan(child + 2 + childLength, 6).SequenceEqual(ColumnMetadataEndMarker))
                    widthx10 = childLength == 1 ? payload[0] : (ushort)(payload[0] | (payload[1] << 8));

                child += 2 + childLength;
            }

            if (descriptor is null)
                throw new InvalidDataException($"The column name record of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {contentStart:X} is not followed by a descriptor record.");

            var (valueType, valueTypeSpecification) = ReadColumnValueType(descriptor);
            var columnType = roleCode switch
            {
                0 when nameTag is 0x88 or 0x83 => SpreadColumnType.Y,
                1 => SpreadColumnType.Ignore,
                2 => SpreadColumnType.YErr,
                3 => SpreadColumnType.X,
                4 => SpreadColumnType.Label,
                5 => SpreadColumnType.Z,
                6 => SpreadColumnType.XErr,
                7 => SpreadColumnType.Group,
                8 => SpreadColumnType.Subject,
                _ => SpreadColumnType.Ignore
            };

            var longName = ReadColumnLongName(data, contentEnd, areaEnd, window, expectedOrdinal);

            position = longName.NextOffset;
            return new ColumnDesignation(position, ordinal, flag, columnName, columnType, valueType, valueTypeSpecification,
                widthx10, rowCount, longName.LongName, longName.Unit, longName.Comment);
        }

        /// <summary>Derives the value type and its specification from the descriptor record of a column designation.</summary>
        /// <exception cref="InvalidDataException">The descriptor is of an unknown shape.</exception>
        static (ValueType ValueType, ValueTypeSpecification? ValueTypeSpecification) ReadColumnValueType(TLVRecord descriptor)
        {
            var payload = descriptor.Payload.Span;

            // Some TextNumeric headers combine the type and metadata in one record.
            bool extendedTextNumeric = descriptor.Tag == 0x88 && IsExtendedTextNumericDescriptor(payload);

            switch (descriptor.Tag)
            {
                case 0x8d or 0x8f or 0x8a or 0x8b:
                    return (ValueType.Numeric, null);

                case 0x88 when extendedTextNumeric:
                    return (ValueType.TextNumeric, null);

                case 0x88 when payload.Length is 1 or 2:
                    if (payload[0] is 0x10 or 0x20 or 0x30 or 0x40 or 0x50)
                    {
                        var numericSpecification = payload[0] switch
                        {
                            0x10 => ValueTypeSpecification.Numeric_Scientific,
                            0x20 => ValueTypeSpecification.Numeric_Engineering,
                            0x30 => ValueTypeSpecification.Numeric_DecimalWithMarks,
                            0x40 => ValueTypeSpecification.Numeric_Scientific,
                            0x50 => ValueTypeSpecification.Numeric_UserDefined,
                            _ => throw new InvalidDataException($"The value type descriptor at offset {descriptor.Offset:X} has the unknown numeric format code {payload[0]:X2}.")
                        };
                        return (ValueType.Numeric, numericSpecification);
                    }

                    var valueType = payload[0] switch
                    {
                        1 => ValueType.Text,
                        2 => ValueType.Time,
                        3 => ValueType.Date,
                        4 => ValueType.Month,
                        5 => ValueType.Day,
                        9 => ValueType.TextNumeric,
                        _ => throw new InvalidDataException($"The value type descriptor at offset {descriptor.Offset:X} has the unknown value type code {payload[0]:X2}.")
                    };
                    // The value type code is the high byte of the specification, the optional second byte its format.
                    var specification = valueType is ValueType.Text or ValueType.Time or ValueType.Date or ValueType.Month or ValueType.Day
                        ? (ValueTypeSpecification)((payload[0] << 8) | (payload.Length == 2 ? payload[1] : 0))
                        : (ValueTypeSpecification?)null;
                    return (valueType, specification);

                case 0x88 when payload.Length == 9:
                    if (IsExtendedDateDescriptor(payload))
                        return (ValueType.Date, (ValueTypeSpecification)((payload[0] << 8) | payload[1]));

                    var binaryOrColor = payload[0] switch
                    {
                        0x0e => ValueType.Binary,
                        0x0f => ValueType.Color,
                        _ => throw new InvalidDataException($"The value type descriptor at offset {descriptor.Offset:X} has the unknown nine byte type code {payload[0]:X2}.")
                    };
                    return (binaryOrColor, null);

                default:
                    throw new InvalidDataException($"The value type descriptor at offset {descriptor.Offset:X} has the unexpected tag {descriptor.Tag:X2}.");
            }
        }

        /// <summary>Reads the long name field that closes a column designation.</summary>
        /// <remarks>
        /// The field starts with the tag byte that the byte count of the designation left out. Behind the tag comes the
        /// byte count of a metadata block, which is empty for the default formats, then a <c>0A</c> byte, the byte count of
        /// the text block, the byte count of the text itself, the text with its terminating zero byte and the closing
        /// sequence <c>0A 00</c>. The three texts of the field are separated by a carriage return and a line feed.
        /// </remarks>
        /// <exception cref="InvalidDataException">The field does not have the described shape.</exception>
        static (int NextOffset, string LongName, string Unit, string Comment) ReadColumnLongName(byte[] data, int offset, int areaEnd, WindowRecord window, int expectedOrdinal)
        {
            if (!(offset + 2 < areaEnd))
                throw new InvalidDataException($"The {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} is not followed by its long name field.");

            var metadataLength = data[offset + 1];
            int prefixLength;
            if (metadataLength == 0)
            {
                bool hasNoMetadataMarker = offset >= 3 && data[offset - 3] == 0x84 && data[offset - 2] == 0x01 && data[offset - 1] == 0x08;
                bool isEmptyField = data[offset] == 0xa2 && offset + 3 < areaEnd && data[offset + 2] == 0x00 && data[offset + 3] == 0x00;
                if (!hasNoMetadataMarker && !isEmptyField)
                    throw new InvalidDataException($"The long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} announces no metadata without a recognized empty-field marker.");
                prefixLength = 2;
            }
            else
            {
                if (!(offset + 2 + metadataLength < areaEnd && data[offset + 2 + metadataLength] == 0x0a))
                    throw new InvalidDataException($"The metadata block of the long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} is not closed by 0A.");
                prefixLength = 3 + metadataLength;
            }

            if (!(offset + prefixLength < areaEnd))
                throw new InvalidDataException($"The long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} is truncated.");

            var outerLength = data[offset + prefixLength];
            if (outerLength == 0)
                return (offset + prefixLength + 2, string.Empty, string.Empty, string.Empty);

            if (outerLength < 2 || !(offset + prefixLength + 2 + outerLength + 1 < areaEnd))
                throw new InvalidDataException($"The long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} announces the invalid length {outerLength:X2}.");

            var textLength = data[offset + prefixLength + 1];
            var textOffset = offset + prefixLength + 2;
            var payloadLength = outerLength - 1;
            var terminatorOffset = textOffset + payloadLength - 1;
            if (textLength < 1 || data[terminatorOffset] != 0x00 || data[terminatorOffset + 1] != 0x0a || data[terminatorOffset + 2] != 0x00)
                throw new InvalidDataException($"The long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} is not closed by a zero byte and 0A 00.");

            string text;
            if (textLength == payloadLength)
            {
                text = Encoding.UTF8.GetString(data, textOffset, payloadLength - 1);
            }
            else if (textLength + 3 < payloadLength &&
                data.AsSpan(textOffset + textLength, 3).SequenceEqual(new byte[] { 0xc1, 0x59, 0x07 }))
            {
                // Origin stores the YYYY date-format token as C1 59 07; the inner length ends just before it.
                var prefix = Encoding.UTF8.GetString(data, textOffset, textLength);
                var suffixLength = payloadLength - textLength - 4;
                var suffix = Encoding.UTF8.GetString(data, textOffset + textLength + 3, suffixLength);
                text = prefix + "YYYY" + suffix;
            }
            else
            {
                throw new InvalidDataException($"The long name field of the {expectedOrdinal}. column designation of the worksheet window \"{window.Name}\" at offset {offset:X} does not announce a consistent text length.");
            }

            var parts = text.Split("\r\n", 3, StringSplitOptions.None);
            return (terminatorOffset + 3, parts[0], parts.Length > 1 ? parts[1] : string.Empty, parts.Length > 2 ? parts[2] : string.Empty);
        }

        /// <summary>Applies the designations of a sheet to the columns of that sheet in the object model.</summary>
        /// <exception cref="InvalidDataException">The sheet does not hold exactly the designated number of columns.</exception>
        void ApplyColumnDesignations(WindowRecord window, int sheetNumber, IReadOnlyList<ColumnDesignation> designations)
        {
            var builder = GetOrCreateBookBuilder(window.Name);
            var sheetPosition = builder.GetOrCreateSheetPosition(sheetNumber);
            var columns = builder.Sheets[sheetPosition].Columns;
            if (columns.Count != designations.Count)
                throw new InvalidDataException($"The worksheet window \"{window.Name}\" designates {designations.Count} columns of its sheet {sheetNumber}, but the sheet holds {columns.Count}.");

            for (int i = 0; i < designations.Count; ++i)
            {
                var designation = designations[i];
                var column = columns[i];
                column.Name = designation.Name;
                column.ColumnType = designation.ColumnType;
                column.ValueType = designation.ValueType;
                if (designation.ValueTypeSpecification is { } specification)
                    column.ValueTypeSpecification = specification;
                column.Widthx10 = designation.Widthx10;
                if (designation.RowCount > 0)
                    column.EndRow = designation.RowCount;
                column.LongName = designation.LongName;
                column.Unit = designation.Unit;
                column.Comment = designation.Comment;
            }
        }

        /// <summary>Returns the first offset at which the pattern occurs in the given range, or -1.</summary>
        static int IndexOf(byte[] data, ReadOnlySpan<byte> pattern, int start, int end)
        {
            for (int i = start; i + pattern.Length <= end; ++i)
                if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
                    return i;

            return -1;
        }

        /// <summary>The plot role, value type, display width and texts a column designation announces.</summary>
        /// <param name="NextOffset">The offset directly behind the designation.</param>
        /// <param name="Ordinal">The column position the designation announces, counting the worksheet columns of the whole file.</param>
        /// <param name="Flag">The flag of the designation header.</param>
        /// <param name="Name">The short name of the column.</param>
        /// <param name="ColumnType">The plot role of the column.</param>
        /// <param name="ValueType">The value type the column declares.</param>
        /// <param name="ValueTypeSpecification">The value type specification, or <see langword="null"/> when the designation does not carry one.</param>
        /// <param name="Widthx10">The display width in tenths of a column unit.</param>
        /// <param name="RowCount">The number of rows the designation announces, or 0 when it announces none.</param>
        /// <param name="LongName">The long name of the column.</param>
        /// <param name="Unit">The unit of the column.</param>
        /// <param name="Comment">The comment of the column.</param>
        public sealed record ColumnDesignation(int NextOffset, byte Ordinal, byte Flag, string Name, SpreadColumnType ColumnType,
            ValueType ValueType, ValueTypeSpecification? ValueTypeSpecification, ushort Widthx10, int RowCount, string LongName, string Unit, string Comment);

        /// <summary>Reads the description of a sheet together with the name record behind it.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the tag of the sheet description.</param>
        /// <param name="areaEnd">The offset of the preview image that closes the area of the window.</param>
        /// <param name="window">The description of the window the sheet belongs to.</param>
        /// <param name="sheetNumber">The one-based number of the sheet.</param>
        /// <param name="columnCount">The number of columns the sheet announces.</param>
        /// <returns>The offset, the offset behind the record, and the name of the sheet.</returns>
        /// <remarks>
        /// The children of the sheet description are walked with the ordinary record framing. The pair <c>C0 FF</c> is
        /// skipped while walking: it stands behind every child whose payload is the single byte <c>FC</c>, and in front of
        /// the <c>8E</c> record that introduces the name record.
        /// </remarks>
        /// <exception cref="InvalidDataException">The description is truncated, its children do not walk, or the name
        /// record behind it does not have the described shape.</exception>
        (int Offset, int NextOffset, string Name) ReadSheetDescription(byte[] data, int offset, int areaEnd, WindowRecord window,
            ReadOnlySpan<byte> subHeader, byte identifierTag, out int sheetNumber, out int columnCount)
        {
            sheetNumber = 1;
            columnCount = 0;

            var parentRecord = ReadParentTLVRecord(data, offset);

            var payloadEnd = parentRecord.NextOffset;

            if (!parentRecord.SubHeader.Span.SequenceEqual(subHeader))
                throw new InvalidDataException($"The sheet description of the worksheet window \"{window.Name}\" at offset {offset:X} does not start with the sub header {BitConverter.ToString(subHeader.ToArray()).Replace('-', ' ')}.");

            // Walk the children to collect the column count and the ordinal of the sheet. The ordinal marker of the first
            // sheet is 84 01 07; a later sheet carries 80 01 07 with the ordinal of its predecessor in the record in front.
            byte ordinalOfPredecessor = 0;
            bool columnCountExpected = false;


            foreach (var child in parentRecord.Children.OfType<TLVRecord>())
            {
                if (child.Tag == identifierTag && child.Payload.Length == 8)
                {
                    // The eight byte record is the identifier of the sheet. It occurs exactly once, and the number of
                    // columns of the sheet is stored in the record directly behind it.
                    if (columnCountExpected)
                        throw new InvalidDataException($"The identifier record of the sheet description of the worksheet window \"{window.Name}\" at offset {child.Offset:X} occurs a second time.");

                    columnCountExpected = true;
                }
                else if (columnCountExpected)
                {
                    if (child.Tag == 0x89 && child.Payload.Length == 1)
                        columnCount = child.Payload.Span[0];
                    else if (!(child.Tag == 0x8d && child.Payload.Length == 1))
                        throw new InvalidDataException($"The identifier record of the sheet description of the worksheet window \"{window.Name}\" is not followed by the column count record 89 or the empty sheet record 8d, but by {child.Tag:X2}.");

                    columnCountExpected = false;
                }

                if (child.Tag == 0x80 && child.Payload.Length == 1 && child.Payload.Span[0] == 0x07)
                    sheetNumber = ordinalOfPredecessor + 1;
                else if (child.Tag == 0x84 && child.Payload.Length == 1 && child.Payload.Span[0] == 0x07)
                    sheetNumber = 1;
                else if (child.Tag == 0x80 && child.Payload.Length == 1 && child.Payload.Span[0] > 0)
                    ordinalOfPredecessor = child.Payload.Span[0];
            }

            if (columnCountExpected)
                throw new InvalidDataException($"The identifier record of the sheet description of the worksheet window \"{window.Name}\" is not followed by the column count of the sheet.");

            // The name record follows the description directly.
            if (!(payloadEnd + 2 <= data.Length) || data[payloadEnd] is not (0xa4 or 0xa6))
                throw new InvalidDataException($"The sheet description of the worksheet window \"{window.Name}\" at offset {offset:X} is not followed by a sheet name record at offset {payloadEnd:X}.");

            var nameLength = data[payloadEnd + 1];
            var nameTrailer = identifierTag == 0x90 ? MatrixSheetNameTrailer : SheetNameTrailer;
            if (!(nameLength > 0 && payloadEnd + 2 + nameLength + nameTrailer.Length <= areaEnd))
                throw new InvalidDataException($"The sheet name record of the worksheet window \"{window.Name}\" at offset {payloadEnd:X} is truncated.");

            if (!data.AsSpan(payloadEnd + 2 + nameLength, nameTrailer.Length).SequenceEqual(nameTrailer))
                throw new InvalidDataException($"The sheet name record of the worksheet window \"{window.Name}\" at offset {payloadEnd:X} is not closed by {BitConverter.ToString(nameTrailer.ToArray()).Replace('-', ' ')}.");

            // The byte count of the name record includes the terminating zero byte when present; it is not part of the name.
            var nameBytes = nameLength;
            if (data[payloadEnd + 1 + nameLength] == 0x00)
                --nameBytes;

            var name = Encoding.UTF8.GetString(data, payloadEnd + 2, nameBytes);
            return (payloadEnd, payloadEnd + 2 + nameLength + nameTrailer.Length, name);
        }

        /// <summary>Reads a byte run that is framed by its own byte count and closed by a single <c>0A</c> byte.</summary>
        /// <param name="data">The complete project bytes.</param>
        /// <param name="offset">The offset of the byte count of the run.</param>
        /// <param name="what">A description of the run for the exception message.</param>
        /// <returns>The decoded text and the offset directly behind the closing <c>0A</c> byte.</returns>
        /// <remarks>A terminating zero byte at the end of the run is not part of the decoded text.</remarks>
        /// <exception cref="InvalidDataException">The run has no valid byte count, reaches behind the file, or is not
        /// closed by <c>0A</c>.</exception>
        static (string Value, int NextOffset) ReadLengthPrefixedRun(byte[] data, int offset, string what)
        {
            var position = offset;
            if (!TryReadVariableInteger(data, ref position, out var length) || length == 0)
                throw new InvalidDataException($"The {what} at offset {offset:X} has no valid byte count.");

            if (!(position + length <= data.Length))
                throw new InvalidDataException($"The {what} at offset {offset:X} reaches behind the end of the file.");

            var textLength = data[position + length - 1] == 0x00 ? (int)length - 1 : (int)length;
            var value = Encoding.UTF8.GetString(data, position, textLength);
            position += (int)length;

            if (!(position < data.Length && data[position] == 0x0a))
                throw new InvalidDataException($"The {what} at offset {offset:X} is not closed by 0A.");

            return (value, position + 1);
        }

        /// <summary>Splits the long name and the comment of a window and applies both to the window of the object model.</summary>
        /// <param name="window">The description of the window.</param>
        /// <param name="longNameAndComment">The text block behind the window description, which holds the long name and
        /// the comment separated by a carriage return and a line feed.</param>
        void ApplyWindowLongNameAndComment(WindowRecord window, string longNameAndComment)
        {
            var separator = longNameAndComment.IndexOf("\r\n", StringComparison.Ordinal);
            var longName = separator < 0 ? longNameAndComment : longNameAndComment[..separator];
            var comment = separator < 0 ? string.Empty : longNameAndComment[(separator + 2)..];

            switch (ReadWindowKind(window))
            {
                case WindowKind.Worksheet:
                    {
                        var book = GetOrCreateBookBuilder(window.Name).Book;
                        book.LongName = longName;
                        book.Comment = comment;
                        break;
                    }
                case WindowKind.Matrix:
                    {
                        var matrix = GetOrCreateMatrix(window.Name);
                        matrix.LongName = longName;
                        matrix.Comment = comment;
                        break;
                    }
                case WindowKind.Graph:
                    {
                        var graph = GetOrCreateGraph(window.Name);
                        graph.LongName = longName;
                        graph.Comment = comment;
                        break;
                    }
            }
        }

        /// <summary>Returns the matrix of the object model with the given name, creating it when it is missing.</summary>
        Matrix GetOrCreateMatrix(string name)
        {
            if (!_matricesByName.TryGetValue(name, out var matrix))
            {
                matrix = new Matrix { Name = name };
                _matricesByName.Add(name, matrix);
                Matrices.Add(matrix);
            }

            return matrix;
        }

        /// <summary>Returns the graph of the object model with the given name, creating it when it is missing.</summary>
        Graph GetOrCreateGraph(string name)
        {
            if (!_graphsByName.TryGetValue(name, out var graph))
            {
                graph = new Graph { Name = name };
                _graphsByName.Add(name, graph);
                Graphs.Add(graph);
            }

            return graph;
        }

        /// <summary>Applies the name of a sheet to the sheet of the object model.</summary>
        /// <param name="window">The description of the worksheet window.</param>
        /// <param name="sheetNumber">The one-based number of the sheet.</param>
        /// <param name="columnCount">The number of columns the sheet announces.</param>
        /// <param name="name">The name of the sheet.</param>
        void ApplySheetName(WindowRecord window, int sheetNumber, int columnCount, string name)
        {
            var builder = GetOrCreateBookBuilder(window.Name);
            var sheet = builder.Sheets[builder.GetOrCreateSheetPosition(sheetNumber)];
            sheet.Name = name;
        }

        /// <summary>Applies the name of a sheet to the sheet of a matrix of the object model.</summary>
        /// <param name="window">The description of the matrix window.</param>
        /// <param name="sheetNumber">The one-based number of the matrix sheet.</param>
        /// <param name="columnCount">The number of columns declared by the matrix sheet.</param>
        /// <param name="name">The name of the sheet.</param>
        void ApplyMatrixSheetName(WindowRecord window, int sheetNumber, int columnCount, string name)
        {
            var matrix = GetOrCreateMatrix(window.Name);
            while (matrix.Sheets.Count < sheetNumber)
                matrix.Sheets.Add(new MatrixSheet(string.Empty, matrix.Sheets.Count));

            var sheet = matrix.Sheets[sheetNumber - 1];
            sheet.Name = name;
            if (columnCount <= 0 || columnCount > short.MaxValue)
                return;

            sheet.ColumnCount = (short)columnCount;
            foreach (var dataset in matrix.Datasets)
            {
                if (dataset.Sheet != sheetNumber - 1)
                    continue;

                if (dataset.NumRows % columnCount == 0 && dataset.NumRows / columnCount <= short.MaxValue)
                    sheet.RowCount = (short)(dataset.NumRows / columnCount);

                sheet.Data = dataset.Data.Select(value => value.AsDouble()).ToList();
                if (dataset.ImaginaryData is { } imaginaryData)
                    sheet.ImaginaryData = imaginaryData.ToList();
                break;
            }
        }

        /// <summary>Reads the named coordinate properties from the remaining area of a matrix window.</summary>
        void ApplyMatrixCoordinates(byte[] data, int startOffset, int areaEnd, WindowRecord window, int sheetNumber)
        {
            var matrix = GetOrCreateMatrix(window.Name);
            if (matrix.Sheets.Count < sheetNumber)
                return;

            var sheet = matrix.Sheets[sheetNumber - 1];
            if (TryReadMatrixCoordinate(data, startOffset, areaEnd, "X1", out var x1))
                sheet.X1 = x1;
            if (TryReadMatrixCoordinate(data, startOffset, areaEnd, "X2", out var x2))
                sheet.X2 = x2;
            if (TryReadMatrixCoordinate(data, startOffset, areaEnd, "Y1", out var y1))
                sheet.Y1 = y1;
            if (TryReadMatrixCoordinate(data, startOffset, areaEnd, "Y2", out var y2))
                sheet.Y2 = y2;
        }

        /// <summary>Reads one coordinate property when its complete record is present in the matrix window area.</summary>
        static bool TryReadMatrixCoordinate(byte[] data, int startOffset, int areaEnd, string name, out double value)
        {
            value = default;
            ReadOnlySpan<byte> prefix = [0xa6, 0x01, 0x28, 0x94, 0x01, 0xff, 0x92, 0x00, 0x80];
            var marker = new byte[] { 0x91, 0x02, (byte)name[0], (byte)name[1] };
            var area = data.AsSpan(startOffset, areaEnd - startOffset);
            var markerOffset = area.IndexOf(marker);
            if (markerOffset < 0)
                return false;

            var position = startOffset + markerOffset + marker.Length;
            if (position + prefix.Length + 1 > areaEnd || !data.AsSpan(position, prefix.Length).SequenceEqual(prefix))
                throw new InvalidDataException($"The matrix coordinate property {name} at offset {position - marker.Length:X} has an unexpected record prefix.");

            position += prefix.Length;
            var encodedLength = data[position++];
            if (encodedLength == 0 || position + encodedLength > areaEnd)
                throw new InvalidDataException($"The matrix coordinate property {name} at offset {position - prefix.Length - marker.Length - 1:X} has an invalid encoded length {encodedLength:X2}.");

            var encoded = data.AsSpan(position, encodedLength);
            string text;
            if (encoded.Length >= 2 && encoded[0] == encoded.Length - 2 && encoded[^1] is >= 0x8d and <= 0x90)
            {
                text = Encoding.ASCII.GetString(encoded.Slice(1, encoded.Length - 2));
            }
            else if (encoded.Length == 3 && encoded[0] is 0xc0 or 0xc1 && encoded[1] == (byte)'9' && encoded[2] is 0x8d or 0x8e)
            {
                // The matrix fixtures store runs of three and four nines in this compact form.
                text = new string('9', encoded[0] - 0xbd);
            }
            else
            {
                throw new InvalidDataException($"The matrix coordinate property {name} at offset {position:X} has an unsupported value encoding.");
            }

            if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value))
                throw new InvalidDataException($"The matrix coordinate property {name} at offset {position:X} does not contain a valid number.");

            return true;
        }

        /// <summary>Adds a notes window of the record stream to the object model.</summary>
        /// <param name="note">The notes entry of the record stream.</param>
        /// <remarks>
        /// The text of a notes entry holds the long name and the comment of the window in front of the content of the
        /// note; the content starts behind the first line feed that is not the second byte of a carriage return and line
        /// feed pair.
        /// </remarks>
        void AddNoteToDOM(NoteRecord note)
        {
            var model = new Note { Name = note.Name };

            var contentStart = note.Text.Length;
            for (int i = 0; i < note.Text.Length; ++i)
            {
                if (note.Text[i] == '\n' && (i == 0 || note.Text[i - 1] != '\r'))
                {
                    contentStart = i + 1;
                    break;
                }
            }

            // The lone line feed that ends the head belongs to the head: it closes the comment of the window.
            var head = contentStart < note.Text.Length ? note.Text[..(contentStart - 1)] : note.Text;
            var separator = head.IndexOf("\r\n", StringComparison.Ordinal);
            model.LongName = separator < 0 ? head : head[..separator];
            model.Comment = separator < 0 ? string.Empty : head[(separator + 2)..];
            model.Text = note.Text[contentStart..];

            Notes.Add(model);
        }

        /// <summary>Reads the folder structure of the project tree and applies the folder of every window.</summary>
        /// <param name="tree">The block the project tree was read into.</param>
        /// <remarks>
        /// <para>
        /// The block holds one entry per folder: a folder entry is directly followed by its file entries and then by its
        /// sub folders. The first entry is the invisible root entry, which carries the project name and is not part of any
        /// folder path. A file entry names a window by its ordinal within all windows of the project, notes windows
        /// included; a notes entry carries no ordinal of its own, so the ordinals that no other entry uses are exactly the
        /// positions of the notes windows.
        /// </para>
        /// <para>
        /// The described windows fill the used ordinals in the order of their descriptions, which is the order of the
        /// window section, and the notes windows fill the free ordinals in the order of the note and folder section.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">An entry of the tree does not have the described shape, or the ordinals
        /// of the tree do not fit the windows of the project.</exception>
        void ApplyProjectTree(ProjectTreeRecord tree)
        {
            var data = tree.Payload;
            var end = data.Length;

            var folderOfOrdinal = new Dictionary<int, string>();
            var notesFolders = new List<string>();

            // The root entry names the project and is not part of any path; its sub folders start the paths.
            var position = ReadFolderEntry(data, 5 + ProjectTreeMarker.Length, end, null, folderOfOrdinal, notesFolders);

            while (position < end && data.Span[position] == 0)
                ++position;
            if (position < end)
                throw new InvalidDataException($"The project tree at offset {tree.Offset:X} holds {end - position} unread bytes behind its last folder entry.");

            var describedWindows = new List<Window>();
            foreach (var record in _records)
                if (record is WindowRecord windowRecord)
                {
                    var model = ModelOfWindowRecord(windowRecord);
                    if (model is not null)
                        describedWindows.Add(model);
                }

            var usedOrdinals = new List<int>(new SortedSet<int>(folderOfOrdinal.Keys));
            var totalWindows = describedWindows.Count + notesFolders.Count;

            var freeOrdinals = new List<int>();
            for (int ordinal = 0; ordinal < totalWindows; ++ordinal)
                if (!folderOfOrdinal.ContainsKey(ordinal))
                    freeOrdinals.Add(ordinal);

            if (freeOrdinals.Count != notesFolders.Count)
                throw new InvalidDataException($"The project tree at offset {tree.Offset:X} leaves {freeOrdinals.Count} ordinals free for the {notesFolders.Count} notes windows of the project.");

            if (usedOrdinals.Count != describedWindows.Count)
                throw new InvalidDataException($"The project tree at offset {tree.Offset:X} names {usedOrdinals.Count} windows by their ordinal, but the project holds {describedWindows.Count} described windows.");

            var folderByOrdinal = new string[totalWindows];
            for (int i = 0; i < usedOrdinals.Count; ++i)
                folderByOrdinal[usedOrdinals[i]] = folderOfOrdinal[usedOrdinals[i]];
            for (int i = 0; i < freeOrdinals.Count; ++i)
                folderByOrdinal[freeOrdinals[i]] = notesFolders[i];

            for (int i = 0; i < describedWindows.Count; ++i)
                describedWindows[i].FolderName = folderByOrdinal[usedOrdinals[i]];
            for (int i = 0; i < Notes.Count && i < freeOrdinals.Count; ++i)
                Notes[i].FolderName = folderByOrdinal[freeOrdinals[i]];
        }

        /// <summary>Reads one folder entry of the project tree.</summary>
        /// <param name="data">The payload of the project tree block.</param>
        /// <param name="offset">The offset of the tag of the folder entry.</param>
        /// <param name="end">The offset directly behind the last byte of the block.</param>
        /// <param name="parentPath">The path of the parent folder, <see langword="null"/> for the invisible root entry.</param>
        /// <param name="folderOfOrdinal">The folder path of every window named by an ordinal.</param>
        /// <param name="notesFolders">The folder paths of the folders that hold a notes window.</param>
        /// <returns>The offset directly behind the entry.</returns>
        /// <exception cref="InvalidDataException">The entry does not have the shape described in Findings.md.</exception>
        int ReadFolderEntry(ReadOnlyMemory<byte> data, int offset, int end, string? parentPath, Dictionary<int, string> folderOfOrdinal, List<string> notesFolders)
        {
            var span = data.Span;
            if (!(offset + 2 <= end && span[offset] == 0x80))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} does not start with the record 80.");

            var position = offset + 1;
            if (!TryReadSpanVariableInteger(span, ref position, out var headerLength) || headerLength < 2)
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} has no valid header length.");

            position += (int)headerLength;
            if (!(position < end && span[position] == 0x00))
                throw new InvalidDataException($"The header of the folder entry of the project tree at offset {offset:X} is not followed by 00.");
            ++position;

            if (!(position + 5 <= end))
                throw new InvalidDataException($"The name of the folder entry of the project tree at offset {offset:X} is truncated.");

            var nameLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(position, 4));
            position += 4;
            if (!(span[position] == 0x0a))
                throw new InvalidDataException($"The name of the folder entry of the project tree at offset {offset:X} is not introduced by 0A.");
            ++position;

            if (!(nameLength >= 1 && position + nameLength <= end && span[position + nameLength - 1] == 0x00))
                throw new InvalidDataException($"The name of the folder entry of the project tree at offset {offset:X} is not a NUL terminated run of {nameLength} bytes.");

            var name = Encoding.UTF8.GetString(span.Slice(position, nameLength - 1));
            position += nameLength;

            if (!span.Slice(position, FolderDescriptionMarker.Length).SequenceEqual(FolderDescriptionMarker))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} does not carry the folder marker.");
            position += FolderDescriptionMarker.Length;

            // The properties block is framed by its own byte count and closed by 0A. A folder without properties carries
            // the byte count 0, and then there is no block and no closing 0A.
            if (!TryReadSpanVariableInteger(span, ref position, out var propertiesLength))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} has no valid properties length.");
            position += (int)propertiesLength;
            if (propertiesLength != 0)
            {
                if (!(position < end && span[position] == 0x0a))
                    throw new InvalidDataException($"The properties block of the folder entry of the project tree at offset {offset:X} is not closed by 0A.");
                ++position;
            }

            if (!span.Slice(position, FolderEntriesMarker.Length).SequenceEqual(FolderEntriesMarker))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} does not carry the entries marker.");
            position += FolderEntriesMarker.Length;

            var path = parentPath is null ? string.Empty : parentPath.Length == 0 ? name : parentPath + "\\" + name;
            if (parentPath is not null)
                Folders.Add(path);

            // The file entries of the folder: a zero byte, the value record, a terminating zero byte.
            if (!(position < end))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} is truncated behind its entries marker.");

            int fileCount = span[position] / 2;
            ++position;
            for (int i = 0; i < fileCount; ++i)
            {
                if (!(position < end && span[position] == 0x00))
                    throw new InvalidDataException($"The file entry {i} of the folder entry of the project tree at offset {offset:X} does not start with 00.");
                ++position;

                position = ReadFileEntry(data, position, end, path, folderOfOrdinal, notesFolders);

                if (!(position < end && span[position] == 0x00))
                    throw new InvalidDataException($"The file entry {i} of the folder entry of the project tree at offset {offset:X} is not closed by 00.");
                ++position;
            }

            if (!(position < end))
                throw new InvalidDataException($"The folder entry of the project tree at offset {offset:X} is truncated behind its file entries.");

            int subFolderCount = span[position] / 2;
            ++position;
            for (int i = 0; i < subFolderCount; ++i)
                position = ReadFolderEntry(data, position, end, path, folderOfOrdinal, notesFolders);

            return position;
        }

        /// <summary>Reads one file entry of a folder of the project tree.</summary>
        /// <param name="data">The payload of the project tree block.</param>
        /// <param name="offset">The offset of the tag of the value record of the entry.</param>
        /// <param name="end">The offset directly behind the last byte of the block.</param>
        /// <param name="path">The path of the folder that holds the window.</param>
        /// <param name="folderOfOrdinal">The folder path of every window named by an ordinal.</param>
        /// <param name="notesFolders">The folder paths of the folders that hold a notes window.</param>
        /// <returns>The offset directly behind the value record.</returns>
        /// <exception cref="InvalidDataException">The value record is not one of the known forms.</exception>
        int ReadFileEntry(ReadOnlyMemory<byte> data, int offset, int end, string path, Dictionary<int, string> folderOfOrdinal, List<string> notesFolders)
        {
            var span = data.Span;
            if (!(offset + 2 <= end && span[offset] == 0x80))
                throw new InvalidDataException($"The file entry of the project tree at offset {offset:X} does not start with the record 80.");

            var position = offset + 1;
            if (!TryReadSpanVariableInteger(span, ref position, out var length))
                throw new InvalidDataException($"The file entry of the project tree at offset {offset:X} has no valid byte count.");

            var payloadEnd = position + (int)length;
            if (!(payloadEnd <= end))
                throw new InvalidDataException($"The file entry of the project tree at offset {offset:X} reaches behind the project tree.");

            var payload = span.Slice(position, (int)length);
            if (payload.SequenceEqual(new ReadOnlySpan<byte>(new byte[] { 0x85 })))
                folderOfOrdinal[0] = path;
            else if (payload.Length == 4 && payload[0] == 0x81 && payload[1] == 0x01)
                folderOfOrdinal[payload[2]] = path;
            else if (payload.SequenceEqual(new ReadOnlySpan<byte>(new byte[] { 0x03, 0x00, 0x00, 0x10, 0x82 })) ||
                     payload.SequenceEqual(new ReadOnlySpan<byte>(new byte[] { 0x05, 0x00, 0x00, 0x10, 0x00, 0x01, 0x80 })))
                notesFolders.Add(path);
            else
                throw new InvalidDataException($"The file entry of the project tree at offset {offset:X} holds the unknown value record {BitConverter.ToString(payload.ToArray()).Replace('-', ' ')}.");

            return payloadEnd;
        }

        /// <summary>Returns the object model that belongs to a window description, or <see langword="null"/> when the
        /// description was not transferred into the model.</summary>
        Window? ModelOfWindowRecord(WindowRecord window)
        {
            switch (ReadWindowKind(window))
            {
                case WindowKind.Worksheet:
                    return _bookBuilders.TryGetValue(window.Name, out var builder) ? builder.Book : null;
                case WindowKind.Matrix:
                    return _matricesByName.TryGetValue(window.Name, out var matrix) ? matrix : null;
                case WindowKind.Graph:
                    return _graphsByName.TryGetValue(window.Name, out var graph) ? graph : null;
                default:
                    return null;
            }
        }

        /// <summary>Reads a 7 bit per byte little-endian unsigned integer out of a byte span.</summary>
        /// <param name="data">The bytes to read from.</param>
        /// <param name="position">On input the offset of the value, on output the offset directly behind it.</param>
        /// <param name="value">The decoded value.</param>
        /// <returns><see langword="true"/> if a complete value was read; otherwise, <see langword="false"/>.</returns>
        static bool TryReadSpanVariableInteger(ReadOnlySpan<byte> data, ref int position, out uint value)
        {
            value = 0;
            for (int shift = 0; shift <= 28; shift += 7)
            {
                if (position >= data.Length)
                    return false;

                byte current = data[position++];
                if (shift == 28 && (current & 0xf0) != 0)
                    return false;

                value |= (uint)(current & 0x7f) << shift;
                if ((current & 0x80) == 0)
                    return true;
            }

            return false;
        }

        /// <summary>A record that carries the name of a sheet of a worksheet.</summary>
        /// <param name="Offset">The offset of the tag of the name record.</param>
        /// <param name="Length">The length of the record including its trailer.</param>
        /// <param name="Payload">The bytes of the record.</param>
        /// <param name="WindowName">The name of the window the sheet belongs to.</param>
        /// <param name="SheetNumber">The one-based number of the sheet.</param>
        /// <param name="ColumnCount">The number of columns the sheet announces.</param>
        /// <param name="Name">The name of the sheet.</param>
        public sealed record SheetNameRecord(int Offset, int Length, ReadOnlyMemory<byte> Payload, string WindowName, int SheetNumber, int ColumnCount, string Name) : IRecord
        {
            /// <summary>Gets a one-line view of the sheet name for the debugger.</summary>
            private string DebuggerDisplay => $"SHEETNAME Offs={Offset:X}, Window={WindowName}, Sheet={SheetNumber}, Columns={ColumnCount}, Name={Name}";

            /// <inheritdoc/>
            public int NextOffset => Offset + Length;

            /// <summary>
            /// Dumps the content to the specified writer.
            /// </summary>
            /// <param name="writer">The writer.</param>
            public void Dump(TextWriter writer)
            {
                writer.WriteLine($"{Offset:X8}: SHEETNAME Window={WindowName} Sheet={SheetNumber} Columns={ColumnCount} Name=\"{Name}\"");
            }
        }
    }
}
