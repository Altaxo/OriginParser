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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Altaxo.Serialization.Origin.Opju
{
    public partial class OriginOpjuParser
    {
        /// <summary>The books in the order the first dataset of a book occurs in the file.</summary>
        private List<Book> _books = [];

        /// <summary>Maps a book name to the sheets of that book that are being filled while its datasets are read.</summary>
        private Dictionary<string, BookBuilder> _bookBuilders = new(StringComparer.Ordinal);

        /// <summary>Maps a matrix name to the matrix that was created for it.</summary>
        private Dictionary<string, Matrix> _matricesByName = new(StringComparer.Ordinal);

        /// <summary>Maps a graph name to the graph that was created for it.</summary>
        private Dictionary<string, Graph> _graphsByName = new(StringComparer.Ordinal);

        /// <summary>Gets the books resolved from the worksheet dataset names, in the order the datasets occur in the file.</summary>
        public IReadOnlyList<Book> Books => _books;

        /// <summary>
        /// Gets the matrices.
        /// </summary>
        public List<Matrix> Matrices { get; set; } = [];

        /// <summary>
        /// Gets the graphs.
        /// </summary>
        public List<Graph> Graphs { get; set; } = [];

        /// <summary>
        /// Gets the notes.
        /// </summary>
        public List<Note> Notes { get; set; } = [];

        /// <summary>
        /// Gets the folders declared in the Origin project.
        /// </summary>
        /// <remarks>
        /// A folder is given by its full path with the sub folders separated by a backslash. The folders are listed in
        /// the order of the project tree, a sub folder directly behind its parent. The invisible root folder of the
        /// tree is not listed.
        /// </remarks>
        public List<string> Folders { get; set; } = [];

        /// <summary>Adds the window a description describes to the DOM, or refines the object that the datasets of the window already created.</summary>
        /// <param name="windowRecord">The description of the window.</param>
        /// <remarks>
        /// <para>
        /// Which kind of window a description describes follows from the child record that names the application which
        /// wrote the project: every one of the 257 descriptions of the fixture corpus holds exactly one child whose payload
        /// ends with the text <c>ORIGIN</c>. That child is <c>83 0D 05 00 04 00 02 11 11 ORIGIN</c> for a worksheet - 240
        /// times - <c>83 0D 04 00 03 00 02 11 11 ORIGIN</c> for a matrix - 15 times - and <c>81 06 ORIGIN</c> for a graph -
        /// 2 times. The 15 matrix markers belong to the 15 windows whose names are the names of the matrix datasets, and
        /// the 240 worksheet markers belong to the 227 windows that hold datasets and the 13 windows of worksheets without
        /// any column.
        /// </para>
        /// <para>
        /// The data column section is read before the window section, so the book or the matrix of a window usually exists
        /// already and only the metadata of the window is added to it. A worksheet window without datasets adds an empty
        /// book, and a graph window adds a <see cref="Graph"/>, which no dataset announces. A notes window carries no name
        /// field in its description and is therefore never a <see cref="WindowRecord"/>; it is read by the note and folder
        /// section.
        /// </para>
        /// <para>
        /// The long name and the comment of a window are not refined here, because they do not stand inside the
        /// description: the block that holds them begins at the first byte behind the description, see the section about
        /// the long name of a window in Findings.md.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The description holds no application marker or holds it more than once,
        /// the marker does not have one of the known shapes, or the dates of the window do not have the described shape.</exception>
        public void ParseWindowRecordToDOM(WindowRecord windowRecord)
        {
            var kind = ReadWindowKind(windowRecord);

            Window window;
            switch (kind)
            {
                case WindowKind.Graph:
                    if (!_graphsByName.TryGetValue(windowRecord.Name, out var graph))
                    {
                        graph = new Graph { Name = windowRecord.Name };
                        _graphsByName.Add(windowRecord.Name, graph);
                        Graphs.Add(graph);
                    }

                    window = graph;
                    break;

                case WindowKind.Matrix:
                    // The matrix of a matrix window is usually there because its dataset was read earlier; only a matrix
                    // without any dataset has to be created here.
                    if (!_matricesByName.TryGetValue(windowRecord.Name, out var matrix))
                    {
                        matrix = new Matrix { Name = windowRecord.Name };
                        _matricesByName.Add(windowRecord.Name, matrix);
                        Matrices.Add(matrix);
                    }

                    window = matrix;
                    break;

                default:
                    window = GetOrCreateBookBuilder(windowRecord.Name).Book;
                    break;
            }

            window.Name = windowRecord.Name;
            window.DescriptionRecord = windowRecord;
            ReadWindowDates(windowRecord, window);
        }

        /// <summary>Returns the kind of window that the description describes, taken from its application marker.</summary>
        /// <remarks>
        /// The marker of a worksheet and of a matrix names the application behind a seven byte prefix whose first four
        /// bytes tell the two kinds apart; the marker of a graph holds the application name alone.
        /// </remarks>
        /// <exception cref="InvalidDataException">The marker is missing, occurs twice, or has an unknown shape.</exception>
        static WindowKind ReadWindowKind(WindowRecord window)
        {
            TLVRecord? marker = null;
            foreach (var child in window.Children.OfType<TLVRecord>())
            {
                if (!EndsWithApplicationName(child.Payload.Span))
                    continue;

                if (marker is not null)
                    throw new InvalidDataException($"The window description at offset {window.Offset:X} holds the application marker more than once.");

                marker = child;
            }

            if (marker is null)
                throw new InvalidDataException($"The window description at offset {window.Offset:X} does not hold the application marker of the application that wrote the project.");

            var payload = marker.Payload.Span;

            if (marker.Tag == 0x83 && payload.Length == 0x0D && EndsWithApplicationName(payload))
            {
                if (payload[..4].SequenceEqual(new byte[] { 0x05, 0x00, 0x04, 0x00 }))
                    return WindowKind.Worksheet;

                if (payload[..4].SequenceEqual(new byte[] { 0x04, 0x00, 0x03, 0x00 }))
                    return WindowKind.Matrix;
            }
            else if (marker.Tag == 0x81 && payload.SequenceEqual(ApplicationName))
            {
                return WindowKind.Graph;
            }

            throw new InvalidDataException($"The application marker at offset {marker.Offset:X} of the window description at offset {window.Offset:X} has the unknown shape {marker.Tag:X2} {payload.Length:X2}.");
        }

        /// <summary>Reads the creation date and - when the description carries one - the modification date of the window.</summary>
        /// <remarks>
        /// The dates are the only timestamps of the window that stand inside its description. They are held by the child
        /// with tag <c>0x86</c>, which announces the creation date and, in 253 of the 257 descriptions, the modification
        /// date as well; the graphs of the corpus hold them in a child with tag <c>0x85</c> behind a one byte prefix. In
        /// one description the run of child records ends in front of the dates record, so no date is recovered there.
        /// </remarks>
        /// <exception cref="InvalidDataException">The description holds the dates more than once, or the dates record has
        /// a length that does not fit the described shapes.</exception>
        static void ReadWindowDates(WindowRecord window, Window domWindow)
        {
            TLVRecord? dates = null;
            foreach (var child in window.Children.OfType<TLVRecord>())
            {
                if (child.Tag is not (0x86 or 0x85) || child.Payload.Length < 8)
                    continue;

                if (dates is not null)
                    throw new InvalidDataException($"The window description at offset {window.Offset:X} holds the dates of the window more than once.");

                dates = child;
            }

            if (dates is null)
                return;

            var payload = dates.Payload.Span;
            int offset;
            if (dates.Tag == 0x86 && (payload.Length == 8 || payload.Length == 0x10))
                offset = 0;
            else if (dates.Tag == 0x85 && payload.Length == 0x11)
                offset = 1;
            else
                throw new InvalidDataException($"The dates record at offset {dates.Offset:X} of the window description at offset {window.Offset:X} has the unexpected length {payload.Length:X2}.");

            domWindow.CreationDate = ReadJulianDay(payload[offset..], dates);

            if (payload.Length - offset >= 16)
                domWindow.ModificationDate = ReadJulianDay(payload[(offset + 8)..], dates);
        }

        /// <summary>Converts the eight bytes of a little-endian Julian day number to a timestamp.</summary>
        /// <remarks>
        /// <c>2440587.5</c> is the Julian day number of the unix epoch. The stored value names no time zone, so the
        /// timestamp is reported with the zero offset.
        /// </remarks>
        /// <exception cref="InvalidDataException">The value is not the Julian day number of a plausible date.</exception>
        static DateTimeOffset ReadJulianDay(ReadOnlySpan<byte> payload, TLVRecord record)
        {
            var days = BinaryPrimitives.ReadDoubleLittleEndian(payload);

            if (!double.IsFinite(days) || days < 2400000 || days > 2600000)
                throw new InvalidDataException($"The record at offset {record.Offset:X} holds {days}, which is not the Julian day number of a plausible date.");

            return new DateTimeOffset(DateTime.UnixEpoch + TimeSpan.FromDays(days - 2440587.5), TimeSpan.Zero);
        }

        /// <summary>Tells whether the payload of a child record ends with the name of the application that wrote the project.</summary>
        static bool EndsWithApplicationName(ReadOnlySpan<byte> payload) =>
            payload.Length >= ApplicationName.Length && payload[^ApplicationName.Length..].SequenceEqual(ApplicationName);

        /// <summary>The name of the application that wrote every project of the fixture corpus.</summary>
        static ReadOnlySpan<byte> ApplicationName => new byte[] { 0x4F, 0x52, 0x49, 0x47, 0x49, 0x4E };

        /// <summary>The kind of window that a window description describes.</summary>
        enum WindowKind
        {
            /// <summary>A worksheet window, which holds the columns of a book.</summary>
            Worksheet,

            /// <summary>A matrix window, which holds the sheets of a matrix.</summary>
            Matrix,

            /// <summary>A graph window.</summary>
            Graph
        }

        /// <summary>Inserts one dataset of the data column section into the DOM.</summary>
        /// <param name="declaringRecord">The parent record that describes the dataset.</param>
        /// <param name="valueBlockRecord">The value block that holds the items of the dataset.</param>
        /// <remarks>
        /// <para>
        /// Whether a dataset holds a worksheet column or the cells of a matrix sheet is announced by the record behind
        /// the dataset name: it is <c>0x10</c> for a worksheet column and <c>0x50</c> or <c>0x51</c> for a matrix, and
        /// every one of the 607 datasets of the fixture corpus carries one of these three values.
        /// </para>
        /// <para>
        /// The window and the sheet a dataset belongs to come from its name: a worksheet dataset is named <c>Book1_A</c>
        /// for sheet 1 and <c>Book1_A@2</c> for sheet 2, a matrix dataset is named after its matrix, e.g. <c>MBook1</c>.
        /// The names of the sheets themselves are not stored in the dataset, so a sheet is identified by its number only,
        /// and a sheet number that no dataset of the book uses yields an empty sheet.
        /// </para>
        /// <para>
        /// The value block is kept as it is encoded; decoding its items into cell values is a separate pass. A member of
        /// the column that the dataset does not determine, such as the plot role or the display format of the column,
        /// keeps the value documented on <see cref="SpreadColumn"/>.
        /// </para>
        /// </remarks>
        public void ParseDataSetToDOM(ParentRecord declaringRecord, ValueBlockRecord valueBlockRecord, ReadOnlyMemory<byte> stringPool)
        {
            var description = ReadDatasetDescription(declaringRecord);
            var column = CreateSpreadColumn(description, declaringRecord, valueBlockRecord, stringPool);

            if (description.IsMatrix)
            {
                if (!_matricesByName.TryGetValue(description.WindowName, out var matrix))
                {
                    matrix = new Matrix { Name = description.WindowName };
                    _matricesByName.Add(description.WindowName, matrix);
                    Matrices.Add(matrix);
                }

                // The datasets of a matrix are its sheets: the dataset of the matrix itself is sheet 1, and a name with
                // an at sign announces another sheet number.
                while (matrix.Sheets.Count < description.SheetNumber)
                    matrix.Sheets.Add(new MatrixSheet(string.Empty, matrix.Sheets.Count));

                column.Sheet = description.SheetNumber - 1;
                matrix.Datasets.Add(column);
            }
            else
            {
                var builder = GetOrCreateBookBuilder(description.WindowName);
                var sheetPosition = builder.GetOrCreateSheetPosition(description.SheetNumber);
                var sheet = builder.Sheets[sheetPosition];

                column.Index = sheet.Columns.Count;
                column.ColIndex = column.Index + 1;

                // The sheet number the dataset name announces is one-based, the sheet index of a column is zero-based.
                column.Sheet = description.SheetNumber - 1;

                // A sheet record is immutable, so the sheet of the book is replaced by the sheet that holds the new column.
                builder.Sheets[sheetPosition] = sheet with { Columns = [.. sheet.Columns, column] };
            }
        }

        /// <summary>Creates the column of a dataset from its description and its value block.</summary>
        static SpreadColumn CreateSpreadColumn(DatasetDescription description, ParentRecord declaringRecord, ValueBlockRecord valueBlockRecord, ReadOnlyMemory<byte> stringPool)
        {
            // The populated-extent marker is established for worksheets, not matrix datasets.
            var blockToDecode = description.IsMatrix
                ? valueBlockRecord with { Item = valueBlockRecord.Item with { PopulatedExtent = -1 } }
                : valueBlockRecord;
            var column = new SpreadColumn(description.DatasetName, description.WidthRecord.Payload.Span[0], [declaringRecord],
                valueBlockRecord, valueBlockRecord.Offset, valueBlockRecord.ItemCount, valueBlockRecord.Payload)
            {
                Name = description.ColumnName,
                NumRows = (int)valueBlockRecord.ItemCount,
                DeserializedDataType = MapDeserializedDataType(valueBlockRecord.Item.ItemType)
            };

            if (blockToDecode.Item.ItemType == ValueBlockItemType.Complex)
                (column.Data, column.ImaginaryData) = DecodeComplexValueBlock(blockToDecode);
            else
                column.Data = DecodeValueBlock(blockToDecode, stringPool);

            return column;
        }

        /// <summary>Maps the item type of a value block to the data type its values were read as.</summary>
        static DeserializedDataType MapDeserializedDataType(ValueBlockItemType itemType) =>
            itemType switch
            {
                ValueBlockItemType.Text => DeserializedDataType.Text,
                ValueBlockItemType.TextNumeric => DeserializedDataType.TextAndNumber,
                ValueBlockItemType.Single => DeserializedDataType.Single,
                ValueBlockItemType.Double => DeserializedDataType.Double,
                ValueBlockItemType.Complex => DeserializedDataType.Complex,
                ValueBlockItemType.Int32 => DeserializedDataType.Int32,
                ValueBlockItemType.UInt32 => DeserializedDataType.UInt32,
                ValueBlockItemType.Int16 => DeserializedDataType.Int16,
                ValueBlockItemType.UInt16 => DeserializedDataType.UInt16,
                ValueBlockItemType.SByte => DeserializedDataType.SByte,
                ValueBlockItemType.Byte => DeserializedDataType.Byte,
                _ => DeserializedDataType.Unknown
            };

        /// <summary>Returns the builder of the book with the given name, adding the book to the DOM when it is new.</summary>
        BookBuilder GetOrCreateBookBuilder(string bookName)
        {
            if (!_bookBuilders.TryGetValue(bookName, out var builder))
            {
                builder = new BookBuilder(bookName);
                _bookBuilders.Add(bookName, builder);
                _books.Add(builder.Book);
            }

            return builder;
        }

        /// <summary>
        /// Reads the description of a dataset from the child records of the parent record that announces it.
        /// </summary>
        /// <param name="parent">The parent record in front of the envelope of the value block of the dataset.</param>
        /// <remarks>
        /// <para>
        /// The description is the run of child records that starts with the width record: the width record announces how
        /// many bytes an element of the value block occupies, the optional marker record and the name record behind it
        /// carry the name of the dataset, and the record behind the name announces the kind of the dataset.
        /// </para>
        /// <para>
        /// Which tags the marker and the name record carry follows the length of the width payload: the one byte width is
        /// followed by the marker <c>91</c> or the name <c>97</c>, the two byte width by <c>90</c> or <c>96</c>, and the
        /// three byte width - which announces an unsigned element type - by <c>8F</c> or <c>95</c>. Where a marker stands,
        /// the name record always has the tag <c>82</c>. The rule holds for all 607 datasets of the fixture corpus.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidDataException">The child records do not describe a dataset.</exception>
        static DatasetDescription ReadDatasetDescription(ParentRecord parent)
        {
            var children = parent.Children;

            // The tag 0x85 is used for other values too, so the payload has to hold a plausible element width: the bytes
            // of the float 1.0 form the record 85 02 F0 3F, which is no width at all.
            var widthIndex = -1;
            for (int i = 0; i < children.Count; ++i)
            {
                if (children[i] is TLVRecord child && child.Tag == 0x85 && IsPlausibleElementWidth(child.Payload.Span))
                {
                    widthIndex = i;
                    break;
                }
            }

            if (widthIndex < 0)
                throw new InvalidDataException($"The parent record at offset {parent.Offset:X} does not hold the element width record of a dataset.");

            var width = (TLVRecord)children[widthIndex];
            var position = widthIndex + 1;

            TLVRecord? nameMarker = null;
            var expectedMarkerTag = width.Payload.Length == 1 ? (byte)0x91 : width.Payload.Length == 2 ? (byte)0x90 : (byte)0x8F;
            if (position < children.Count && children[position] is TLVRecord markerCandidate && markerCandidate.Tag == expectedMarkerTag && markerCandidate.Payload.Length == 1)
            {
                nameMarker = markerCandidate;
                ++position;
            }

            if (position >= children.Count || children[position] is not TLVRecord nameRecord)
                throw new InvalidDataException($"The dataset name record of the dataset at offset {parent.Offset:X} is missing.");

            var expectedNameTag = nameMarker is not null ? (byte)0x82 : width.Payload.Length == 1 ? (byte)0x97 : width.Payload.Length == 2 ? (byte)0x96 : (byte)0x95;
            if (nameRecord.Tag != expectedNameTag)
                throw new InvalidDataException($"The dataset name record at offset {nameRecord.Offset:X} has the tag {nameRecord.Tag:X2} instead of the expected {expectedNameTag:X2}.");

            var datasetName = ReadDatasetName(nameRecord);

            ++position;
            if (position >= children.Count || children[position] is not TLVRecord descriptor)
                throw new InvalidDataException($"The dataset descriptor record of the dataset {datasetName} at offset {parent.Offset:X} is missing.");

            // The descriptor is two or four bytes wide. Its first byte is one of 0xC8, 0xCA and 0xE8, and its second byte
            // announces the kind of the dataset: 0x10 for a worksheet column, 0x50 or 0x51 for the cells of a matrix sheet.
            var descriptorPayload = descriptor.Payload.Span;
            if ((descriptorPayload.Length != 2 && descriptorPayload.Length != 4) || descriptorPayload[0] is not (0xC8 or 0xCA or 0xE8))
                throw new InvalidDataException($"The dataset descriptor record at offset {descriptor.Offset:X} does not have the shape of a dataset descriptor.");

            bool isMatrix;
            if (descriptorPayload[1] == 0x10)
                isMatrix = false;
            else if (descriptorPayload[1] is 0x50 or 0x51)
                isMatrix = true;
            else
                throw new InvalidDataException($"The dataset descriptor record at offset {descriptor.Offset:X} announces the unknown dataset kind {descriptorPayload[1]:X2}.");

            string windowName;
            string columnName;
            int sheetNumber;
            if (isMatrix)
            {
                ReadMatrixDatasetName(datasetName, out windowName, out sheetNumber);
                columnName = string.Empty;
            }
            else
            {
                ReadWorksheetDatasetName(datasetName, out windowName, out columnName, out sheetNumber);
            }

            return new DatasetDescription(width, nameMarker, nameRecord, descriptor, datasetName, isMatrix, windowName, columnName, sheetNumber);
        }

        /// <summary>Tells whether the payload of a record with tag 0x85 announces a plausible element width.</summary>
        /// <remarks>
        /// The one byte form is the width itself, the two byte form is the width of a text numeric column, and the three
        /// byte form is the width of an unsigned type followed by the bytes <c>00 08</c>.
        /// </remarks>
        static bool IsPlausibleElementWidth(ReadOnlySpan<byte> payload) =>
            payload.Length == 1 && payload[0] is 1 or 2 or 4 or 8 or 0x0A or 0x10 or 0x32 ||
            payload.Length == 2 && payload[0] is 0x08 or 0x0A && payload[1] is 0x14 or 0x16 ||
            payload.Length == 3 && payload[0] is 1 or 2 or 4 && payload[1] == 0 && payload[2] == 8;

        /// <summary>Decodes the name of a dataset from the payload of its name record.</summary>
        static string ReadDatasetName(TLVRecord nameRecord)
        {
            string name;
            try
            {
                name = new UTF8Encoding(false, true).GetString(nameRecord.Payload.Span);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException($"The dataset name record at offset {nameRecord.Offset:X} does not hold valid UTF-8 text.", exception);
            }

            if (name.Length == 0)
                throw new InvalidDataException($"The dataset name record at offset {nameRecord.Offset:X} is empty.");

            foreach (var character in name)
                if (char.IsControl(character))
                    throw new InvalidDataException($"The dataset name at offset {nameRecord.Offset:X} holds a control character.");

            return name;
        }

        /// <summary>Splits the name of a worksheet dataset into its book, column and sheet number parts.</summary>
        /// <remarks>
        /// The book name is the part in front of the only underscore of the name, the column name is the part behind it,
        /// and the sheet number is the number behind the at sign; it is 1 when the name holds no at sign.
        /// </remarks>
        static void ReadWorksheetDatasetName(string datasetName, out string bookName, out string columnName, out int sheetNumber)
        {
            int separator = datasetName.IndexOf('_');
            int suffix = separator < 0 ? -1 : datasetName.IndexOf('@', separator + 1);
            int columnEnd = suffix < 0 ? datasetName.Length : suffix;
            sheetNumber = 1;

            if (separator <= 0 || separator != datasetName.LastIndexOf('_') || separator == datasetName.Length - 1 ||
                datasetName.AsSpan(0, separator).Contains('@') || columnEnd == separator + 1 ||
                suffix >= 0 && (!int.TryParse(datasetName.AsSpan(suffix + 1), NumberStyles.None, CultureInfo.InvariantCulture, out sheetNumber) || sheetNumber < 1))
                throw new InvalidDataException($"The worksheet dataset name {datasetName} does not follow the pattern book_column or book_column@sheet.");

            bookName = datasetName[..separator];
            columnName = datasetName[(separator + 1)..columnEnd];
        }

        /// <summary>Splits the name of a matrix dataset into its matrix and sheet number parts.</summary>
        /// <remarks>
        /// A matrix dataset is named after its matrix; the number behind an at sign selects the sheet of that matrix,
        /// just like it does in the name of a worksheet dataset. No dataset of the fixture corpus uses that suffix, so
        /// the rule is taken from the reader of the older <c>.opj</c> format.
        /// </remarks>
        static void ReadMatrixDatasetName(string datasetName, out string matrixName, out int sheetNumber)
        {
            int suffix = datasetName.IndexOf('@');
            sheetNumber = 1;

            if (suffix == 0 || suffix > 0 && (!int.TryParse(datasetName.AsSpan(suffix + 1), NumberStyles.None, CultureInfo.InvariantCulture, out sheetNumber) || sheetNumber < 1))
                throw new InvalidDataException($"The matrix dataset name {datasetName} does not follow the pattern matrix or matrix@sheet.");

            matrixName = suffix < 0 ? datasetName : datasetName[..suffix];
        }

        /// <summary>The parts of a dataset description that were located in the child records of a parent record.</summary>
        /// <param name="WidthRecord">The record that announces how many bytes an element of the value block occupies.</param>
        /// <param name="NameMarkerRecord">The record between the width record and the name record, or <see langword="null"/> when the name follows the width record directly.</param>
        /// <param name="NameRecord">The record that holds the name of the dataset.</param>
        /// <param name="DescriptorRecord">The record behind the name record that announces the kind of the dataset.</param>
        /// <param name="DatasetName">The name of the dataset as it is stored in the file.</param>
        /// <param name="IsMatrix">Whether the dataset holds the cells of a matrix sheet instead of the values of a worksheet column.</param>
        /// <param name="WindowName">The name of the book or matrix the dataset belongs to.</param>
        /// <param name="ColumnName">The name of the column of a worksheet dataset; empty for a matrix dataset.</param>
        /// <param name="SheetNumber">The one-based number of the sheet the dataset belongs to.</param>
        private sealed record DatasetDescription(TLVRecord WidthRecord, TLVRecord? NameMarkerRecord, TLVRecord NameRecord,
            TLVRecord DescriptorRecord, string DatasetName, bool IsMatrix, string WindowName, string ColumnName, int SheetNumber);

        /// <summary>Holds a book while its datasets are read, because a sheet record is immutable and is therefore replaced
        /// whenever a column is added to it.</summary>
        private sealed class BookBuilder
        {
            /// <summary>Initializes a new instance of <see cref="BookBuilder"/> and publishes its sheet list in the book.</summary>
            /// <param name="name">The name of the book.</param>
            public BookBuilder(string name)
            {
                Book = new Book { Name = name };
                Book.Sheets = Sheets;
            }

            /// <summary>Gets the book of this builder.</summary>
            public Book Book { get; }

            /// <summary>Gets the sheets of the book, ordered by their sheet number.</summary>
            public List<Sheet> Sheets { get; } = [];

            /// <summary>Returns the position of the sheet with the given number, inserting empty sheets for the numbers that are missing.</summary>
            /// <param name="number">The one-based sheet number.</param>
            public int GetOrCreateSheetPosition(int number)
            {
                for (int i = 0; i < Sheets.Count; ++i)
                    if (Sheets[i].Number == number)
                        return i;

                // The sheet number is the only thing the dataset names tell about a sheet, so a number that was skipped
                // yields an empty sheet and keeps the position of a sheet in the list tied to its number.
                while (Sheets.Count == 0 || Sheets[^1].Number < number)
                    Sheets.Add(new Sheet(Sheets.Count == 0 ? 1 : Sheets[^1].Number + 1, null, Array.Empty<SpreadColumn>()));

                return Sheets.Count - 1;
            }
        }



        /// <summary>Represents a top-level window with common metadata and appearance settings.</summary>
        public class Window
        {
            /// <summary>Name of the window.</summary>
            public string Name;

            /// <summary>
            /// The long name associated with the window (can contain special chars).
            /// </summary>
            public string LongName;

            /// <summary>
            /// The comment associated with the window.
            /// </summary>
            public string Comment;

            /// <summary>Project tree path of the folder the window is stored in.</summary>
            public string FolderName;

            /// <summary>Which title is displayed for the window.</summary>
            public WindowTitle Title;

            /// <summary>Rectangle that defines the window frame.</summary>
            public Rect FrameRect;

            /// <summary>Creation timestamp of the window.</summary>
            public DateTimeOffset CreationDate;

            /// <summary>Last modification timestamp of the window.</summary>
            public DateTimeOffset ModificationDate;

            /// <summary>
            /// Gets the record that describes the window, or <see langword="null"/> while the window is only announced by
            /// its datasets and has no description of its own yet.
            /// </summary>
            internal WindowRecord? DescriptionRecord;
        }


        /// <summary>A worksheet book (workbook) assembled from the dataset names of its columns.</summary>
        /// <param name="Name">The book name, which is the part before the last underscore of a dataset name.</param>
        /// <param name="Label">The book label. Not recovered yet, therefore always <see langword="null"/>.</param>
        /// <param name="Sheets">The sheets of the book, addressable by their one-based sheet number.</param>
        public class Book : Window
        {
            public IReadOnlyList<Sheet> Sheets { get; set; } = Array.Empty<Sheet>();
        }

        /// <summary>A simple note window containing text.</summary>
        public class Note : Window
        {
            /// <summary>Text content of the note.</summary>
            public string Text;


        }

        public class Graph : Window
        {
        }

        /// <summary>Represents a matrix window containing one or more sheets.</summary>
        public class Matrix : Window
        {
            /// <summary>
            /// Defines the supported header display modes for a matrix.
            /// </summary>
            public enum HeaderViewType
            {
                /// <summary>Show column and row headers.</summary>
                ColumnRow,

                /// <summary>Show X and Y headers.</summary>
                XY
            };

            /// <summary>Index of the active sheet in the matrix.</summary>
            public int ActiveSheet;

            /// <summary>Header view type used by the matrix.</summary>
            public HeaderViewType Header;

            /// <summary>Sheets that belong to this matrix.</summary>
            public List<MatrixSheet> Sheets = [];

            /// <summary>Gets the datasets that hold the encoded cell values of the sheets, in the order in which they occur in the file.</summary>
            public List<SpreadColumn> Datasets { get; } = [];

            /// <summary>Initializes a new instance of <see cref="Matrix"/>.</summary>
            public Matrix()
            {
                ActiveSheet = 0;
                Header = HeaderViewType.ColumnRow;
            }
        }


        /// <summary>A worksheet sheet, identified by the sheet number encoded in the dataset names.</summary>
        /// <param name="Number">The one-based sheet number within the book.</param>
        /// <param name="RowCount">The number of rows. Not recovered yet, therefore always <see langword="null"/>.</param>
        /// <param name="Columns">The columns of the sheet in file order.</param>
        public record Sheet(int Number, int? RowCount, IReadOnlyList<SpreadColumn> Columns)
        {
            /// <summary>Gets or sets the sheet name; empty when it was not recovered.</summary>
            public string Name { get; set; } = string.Empty;
        }


        /// <summary>
        /// Represents a single column of a worksheet: its recovered metadata, the raw encoded data of its value
        /// block, and the cell values decoded from that block.
        /// </summary>
        /// <remarks>
        /// Every member is unresolved right after construction and is filled in only by the parser pass that proves it.
        /// A member that cannot be proven stays <see langword="null"/> when its type offers no value meaning
        /// "unknown", which is the case for <see cref="ValueType"/>, <see cref="DeserializedDataType"/>, the row count
        /// and the decoded values. Members whose type does have a neutral value keep that value instead:
        /// <see cref="SpreadColumnType.Ignore"/> for an unknown plot role, <see cref="ValueTypeSpecification.Numeric_Decimal"/>
        /// for an unknown format, the empty string for an unknown text and 0 for an unknown number or display width.
        /// </remarks>
        public class SpreadColumn : Altaxo.Serialization.Origin.SpreadColumn
        {
            /// <summary>Initializes a new instance of <see cref="SpreadColumn"/> with every member unresolved.</summary>
            /// <param name="name">Name of the column; empty while the column has no resolved dataset name.</param>
            /// <param name="index">Index of the column within its sheet.</param>
            public SpreadColumn(string name = "", int index = 0)
            {
                Name = name;
                Index = index;
                // The display settings below are the defaults Origin applies to a column whose format records are missing.
                SignificantDigits = 6;
                DecimalPlaces = 6;
                NumericDisplayType = NumericDisplayType.DefaultDecimalDigits;
            }

            /// <summary>Initializes a new instance from a dataset located in the project stream, keeping its raw data.</summary>
            /// <param name="datasetName">The dataset name as stored in the file, e.g. <c>Book1_A</c> for sheet 1 or <c>Book1_A@2</c> for sheet 2.</param>
            /// <param name="elementWidth">The element width byte of the width record that introduced the dataset.</param>
            /// <param name="descriptorRecords">The records that make up the dataset header.</param>
            /// <param name="dataStartRecord">The record in which the value block starts.</param>
            /// <param name="dataOffset">The byte offset of the value block within the file, i.e. just behind the envelope's two byte block prefix.</param>
            /// <param name="candidateDataLength">The element count announced by the envelope, when the envelope carries one.</param>
            /// <param name="candidateData">The bytes the scanner could provide for the value block.</param>
            public SpreadColumn(string datasetName, byte elementWidth, IReadOnlyList<IRecord> descriptorRecords,
                IRecord dataStartRecord, int dataOffset, ulong? candidateDataLength, ReadOnlyMemory<byte>? candidateData)
                : this()
            {
                DatasetName = datasetName;
                ElementWidth = elementWidth;
                DescriptorRecords = descriptorRecords;
                DataStartRecord = dataStartRecord;
                DataOffset = dataOffset;
                CandidateDataLength = candidateDataLength;
                CandidateData = candidateData;
            }


            // The members below keep the raw, partly unproven view of the dataset so that a later pass, or a later
            // investigation, can re-examine the bytes the value block was decoded from.
            /// <summary>Gets the element width byte: 1, 2, 4, 8, 16, 50 or 10 (text/numeric) select the value block layout.</summary>
            internal byte ElementWidth { get; init; }
            /// <summary>Gets the records that form the dataset header, from the first recognized header record up to the value block envelope.</summary>
            internal IReadOnlyList<IRecord> DescriptorRecords { get; init; }
            /// <summary>Gets the record in which the value block starts.</summary>
            internal IRecord? DataStartRecord { get; init; }
            /// <summary>Gets the file offset of the value block, i.e. the offset just behind the envelope's two byte block prefix.</summary>
            internal int DataOffset { get; init; }
            /// <summary>Gets the element count announced by the envelope, or <see langword="null"/> when the envelope does not carry one.</summary>
            internal ulong? CandidateDataLength { get; init; }
            // The length and bytes are hypotheses; neither establishes a native block boundary.
            /// <summary>Gets the bytes the scanner made available for the value block, or <see langword="null"/> when they were not available.</summary>
            internal ReadOnlyMemory<byte>? CandidateData { get; init; }
            /// <summary>Gets or sets the records that carry the column designation and value type; <see langword="null"/> when not recovered.</summary>
            internal IReadOnlyList<IRecord>? TypeDescriptorRecords { get; set; }
        }

    }
}
