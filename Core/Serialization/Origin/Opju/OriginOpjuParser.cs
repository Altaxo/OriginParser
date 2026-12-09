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
    /// <summary>
    /// The code page of the names Origin writes one byte per character: the names of the datasets and the short names
    /// of the windows. The long names, the comments and the sheet names are UTF-8 instead.
    /// </summary>
    /// <remarks>
    /// The projects of the corpus were written on machines of a West European locale, whose code page 1252 agrees
    /// with ISO-8859-1 from the byte A0 on - so the byte DF is the sharp s of a German name - and adds the common
    /// punctuation for the bytes from 80 on. The five bytes that 1252 leaves undefined decode to control characters,
    /// which every name check rejects.
    /// </remarks>
    static readonly Encoding LegacyShortNameEncoding = GetLegacyShortNameEncoding();

    static Encoding GetLegacyShortNameEncoding()
    {
      Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
      return Encoding.GetEncoding(1252, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
    }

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
    /// The number of variable-length-prefixed records that follow every value block.
    /// </summary>
    /// <remarks>
    /// The four records are a fixed part of the framing of a data column, so their count does not depend on what they
    /// hold. Most columns leave all four of them empty, which is the byte sequence <c>00 00 00 00</c>; a text/numeric
    /// column stores its string pool in the first one. Since the count is fixed, the run cannot be mistaken for the
    /// zero padding that precedes the next column or for the terminator of the section.
    /// </remarks>
    private const int ValueBlockTrailerRecordCount = 4;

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

    /// <summary>The marker that introduces the note and folder section.</summary>
    private static ReadOnlySpan<byte> NoteSectionHeader => new byte[] { 0x00, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00 };

    /// <summary>Maximum bytes examined for the optional named-value prefix of the note section.</summary>
    private const int MaxNoteSectionPrefixLength = 4096;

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

    /// <summary>The complete input project bytes currently being parsed.</summary>
    private byte[] _fileData;
    /// <summary>The recognized body records, in file order.</summary>
    private List<IRecord> _records = new List<IRecord>();

    /// <summary>Gets the records recognized in the project body, in file order.</summary>
    public IList<IRecord> Records => _records;

    /// <summary>The offset of the first byte of the body, i.e. the byte directly behind the header line.</summary>
    private int _bodyStart;

    /// <summary>Gets the format version from the file header.</summary>
    public string FormatVersion { get; private set; }

    /// <summary>Checks the header of a file without parsing its project body.</summary>
    /// <param name="stream">The readable file stream to check.</param>
    /// <returns>Whether the header is an OPJU header and its format version, or an empty version if it is not.</returns>
    /// <remarks>The check starts at the beginning of the file and restores the original stream position. A valid
    /// header does not guarantee that the rest of the file is valid or that its format version is supported.</remarks>
    public static (bool IsOpju, string FormatVersion) CheckFile(FileStream stream)
    {
      ArgumentNullException.ThrowIfNull(stream);
      var originalPosition = stream.Position;
      try
      {
        stream.Position = 0;
        Span<byte> header = stackalloc byte[4097];
        for (int length = 0; length < header.Length; ++length)
        {
          int next = stream.ReadByte();
          if (next < 0)
            return (false, string.Empty);
          if (next == '\n')
          {
            if (!TryParseHeaderLine(header[..length], out var version))
              return (false, string.Empty);
            // The parser requires seven root-header bytes, but does not interpret them.
            for (int i = 0; i < 7; ++i)
              if (stream.ReadByte() < 0)
                return (false, string.Empty);
            return (true, version);
          }
          header[length] = (byte)next;
        }
        return (false, string.Empty);
      }
      finally
      {
        stream.Position = originalPosition;
      }
    }

    /// <summary>Initializes an empty parser that can later parse a project.</summary>
    public OriginOpjuParser()
    {

    }

    /// <summary>Initializes a parser and immediately reads records from the supplied stream.</summary>
    /// <param name="originFile">The stream containing the project bytes.</param>
    public OriginOpjuParser(Stream originFile)
    {
      ParseIntoRecords(originFile);
    }

    /// <summary>Reads the project at the specified path and partitions its body into records.</summary>
    /// <param name="file">The project file to read.</param>
    /// <returns>The body records in file order.</returns>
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
    /// <param name="data">The project bytes.</param>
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
      _records.Add(new ImageTableOffsetRecord { Offset = _records[^1].NextOffset - 2, Payload = new ReadOnlyMemory<byte>(data, _records[^1].NextOffset - 2, 8) });

      // The image table is not part of the sequential record stream: the preview record points to it with an
      // absolute offset. The images it lists do stand inside the sequential stream, one behind every window
      // description, so they are read here and inserted by ReadWindowSection at their place in that stream.
      var (previewImages, imageTableRecord) = ReadImageTable(data, imageTableOffset);

      // the next record is an Int32-length record, which is the project windows description (size and position of the main window, the size of the project file etc.).
      ReadInt32LengthRecord(data, _records[^1].NextOffset);
      VerifyAnnouncedFileSize(data, (Int32LengthRecord)_records[^1]);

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
      if (!TryParseHeaderLine(data.AsSpan(0, newline), out var version))
        throw new InvalidDataException("Invalid OPJU header line.");
      FormatVersion = version;
      // The body starts immediately after the newline.
      var BodyOffset = newline + 1;
      _bodyStart = BodyOffset;
      if (data.Length - BodyOffset < 7)
        throw new InvalidDataException("The OPJU root header is truncated.");
      _records.Add(new ProjectHeaderRecord { Offset = 0, Payload = new ReadOnlyMemory<byte>(data, 0, BodyOffset + 7) });
    }

    /// <summary>Validates an OPJU header line and extracts its format version.</summary>
    private static bool TryParseHeaderLine(ReadOnlySpan<byte> header, out string version)
    {
      var parts = Encoding.ASCII.GetString(header).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length >= 3 && parts[0] == "CPYUA" &&
          int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _))
      {
        version = parts[1];
        return true;
      }
      version = string.Empty;
      return false;
    }

    /// <summary>Determines whether a byte is within the tag range recognized for TLV records.</summary>
    /// <param name="tag">The candidate tag.</param>
    /// <returns><see langword="true"/> when the tag is between <c>0x80</c> and <c>0xA9</c>, inclusive.</returns>
    public static bool IsValidTLVTag(byte tag) => tag >= 0x80 && tag <= 0xA9;

    /// <summary>Determines whether the two bytes at the offset are one of the breakers of a run of child records.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset to examine.</param>
    /// <returns><see langword="true"/> when the bytes are <c>C0 FF</c>, <c>C1 FF</c> or <c>BF BF</c>.</returns>
    /// <remarks>The breakers are only examined at the boundary between two child records, because the same byte pairs
    /// also occur within the payload of a child record.</remarks>
    static bool IsTwoByteBreaker(byte[] data, int offset) =>
      offset + 1 < data.Length &&
      ((data[offset] == 0xC0 || data[offset] == 0xC1) && data[offset + 1] == 0xFF ||
       data[offset] == 0xBF && data[offset + 1] == 0xBF);

    /// <summary>Frames the byte-counted run that a two byte breaker can introduce.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset of the introducing byte count.</param>
    /// <param name="payloadEndOffset">The offset the parent record ends at.</param>
    /// <param name="run">The framed run.</param>
    /// <returns><see langword="true"/> when the bytes are framed by their byte count.</returns>
    /// <remarks>Such a run is only recognized directly behind a breaker: its introducing byte count is
    /// indistinguishable from other content bytes everywhere else. The payload includes the byte count, so that the
    /// child records stay an exact partition of the content of the parent record.</remarks>
    static bool TryReadByteCountedRun(byte[] data, int offset, int payloadEndOffset, out ByteCountedRunRecord run)
    {
      run = null!;
      if (offset >= payloadEndOffset || data[offset] >= 0x80)
        return false;

      int length = 1 + data[offset];
      if (offset + length > payloadEndOffset)
        return false;

      run = new ByteCountedRunRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, length) };
      return true;
    }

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
        throw new InvalidDataException($"The Int32-length record at offset {offset:X} is missing the leading 0x0A.");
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

    /// <summary>Compares the file size announced by the project header against the actual length of the data.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="headerRecord">The first Int32-length record of the file, the project windows description.</param>
    /// <remarks>
    /// <para>
    /// The payload of the first Int32-length record holds a 64 bit little-endian value at payload offset 115 which
    /// announces the total size of the project file. In every file of both corpora that value is equal to the length
    /// of the file, so a smaller file means that the file was cut off behind the header. This is the only health
    /// check that does not depend on the parser understanding the rest of the file, and it allows distinguishing a
    /// damaged file from a record shape the parser does not know yet.
    /// </para>
    /// <para>
    /// A file that is longer than announced is accepted, because trailing padding behind the last record would not
    /// make the project unreadable.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidDataException">The announced size is missing, or the file is shorter than announced.</exception>
    private void VerifyAnnouncedFileSize(byte[] data, Int32LengthRecord headerRecord)
    {
      const int announcedFileSizeOffset = 115;
      if (headerRecord.Payload.Length < announcedFileSizeOffset + 8)
        throw new InvalidDataException($"The project header record at offset {headerRecord.Offset:X} is too short to hold the announced file size.");

      long announcedSize = BitConverter.ToInt64(headerRecord.Payload.Span.Slice(announcedFileSizeOffset, 8));
      if (announcedSize <= 0)
        throw new InvalidDataException($"The project header record at offset {headerRecord.Offset:X} announces the invalid file size {announcedSize}.");

      if (data.Length < announcedSize)
        throw new InvalidDataException($"The project announces a file size of {announcedSize} bytes, but the file only has {data.Length} bytes. The file appears to be cut off.");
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
      var tableRecord = new ImageTableRecord { Offset = table, Payload = new ReadOnlyMemory<byte>(data, table, tableEnd - table), ImageCount = (int)count };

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
        images.Add(new PngRecord { Offset = entry.Offset, Payload = new ReadOnlyMemory<byte>(data, entry.Offset, entry.Length) });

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
          _records.Add(new Separator000ARecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, temporaryNext - offset) });
          return (true, temporaryNext);
        }
        else
        {
          // we found another byte at ptr, so we build a separator until here
          _records.Add(new Separator000ARecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, ptr - offset) });
          return (true, ptr);
        }
      }
      else // we don't found a 0x0A, so this is just a zero bytes filler record
      {
        if (ptr > offset)
        {
          _records.Add(new ZeroBytesFillerRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, ptr - offset) });
        }
        return (false, ptr);
      }
    }


    /// <summary>Reads the data column section: the data columns of the project followed by its terminator.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset of the first byte of the section.</param>
    /// <remarks>
    /// <para>
    /// The section holds one entry per data column of the project, and the columns follow each other directly. Every
    /// value block is followed by the fixed run of four variable-length-prefixed records described by
    /// <see cref="ReadRunBehindValueBlock"/>. The remaining zero padding either precedes the next column or is part of
    /// the terminator <c>00 00 00 00 00 0A 00</c> that closes the section; the 13 projects without any data column
    /// hold the terminator alone.
    /// </para>
    /// <para>
    /// Any remaining padding is emitted separately as an unknown region so that the record list stays an exact
    /// partition of the file.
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
          // This marker closes the data column section and is also the header of the window section.
          var markerOffset = scan - (DataColumnSectionTerminator.Length - 2);
          RequireBytes(data, markerOffset, DataColumnSectionTerminator, "header of the window section");
          if (paddingOffset < markerOffset)
            _records.Add(new UnknownRegionRecord { Offset = paddingOffset, Payload = new ReadOnlyMemory<byte>(data, paddingOffset, markerOffset - paddingOffset) });
          _records.Add(new WindowSectionHeaderRecord { Offset = markerOffset, Payload = new ReadOnlyMemory<byte>(data, markerOffset, DataColumnSectionTerminator.Length) });
          return;
        }

        if (paddingOffset != scan)
          _records.Add(new UnknownRegionRecord { Offset = paddingOffset, Payload = new ReadOnlyMemory<byte>(data, paddingOffset, scan - paddingOffset) });

        scan = ReadDataColumn(data, scan);
      }
    }

    /// <summary>Reads one data column, including the record and spacer behind its value block.</summary>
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
      var (sectionEnd, stringPool) = ReadRunBehindValueBlock(data, valueBlock.NextOffset);

      // now convert this into a dataset.
      ParseDataSetToDOM(parent, valueBlock, stringPool);

      return sectionEnd;
    }

    /// <summary>Reads the four variable-length-prefixed records behind a value block.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset directly behind the value block.</param>
    /// <returns>The offset of the zero padding in front of the next data column or section terminator, and the
    /// string-pool body when one of the records carries one.</returns>
    /// <remarks>
    /// <para>
    /// Exactly <see cref="ValueBlockTrailerRecordCount"/> records follow every value block, and only their framing is
    /// required: a byte count, that many bytes and the closing <c>0A</c>. What a record holds is not assumed, because
    /// it differs not only between the tags of the value block envelope but between the projects themselves. The
    /// fixture corpus holds the record <c>02 01 00 0A</c> behind the envelope tag <c>0x9B</c>, the empty record behind
    /// the tags <c>0x9D</c> and <c>0x8B</c>, and the string pool behind the tag <c>0x95</c>; other projects hold
    /// property sets named <c>SYSTEM</c> or <c>_SERIES_OBJECT_MORE</c> here, a short record of 14 bytes whose body
    /// starts with <c>05</c>, and stand behind envelope tags the corpus does not show. The content is therefore kept
    /// uninterpreted in the record list.
    /// </para>
    /// <para>
    /// The one exception is the string pool of a text/numeric column: the value block references the strings of the
    /// column by their offsets in the pool, so the pool has to be handed over to the decoder. The pool announces
    /// itself by its name, which is how it is recognized here instead of by the tag of the envelope. It is the first
    /// of the four records whenever one of them carries it.
    /// </para>
    /// </remarks>
    (int NextOffset, ReadOnlyMemory<byte> StringPool) ReadRunBehindValueBlock(byte[] data, int offset)
    {
      ReadOnlyMemory<byte> stringPool = default;
      var scan = offset;

      for (var slot = 0; slot < ValueBlockTrailerRecordCount; ++slot)
      {
        var (run, nextOffset) = VariableLengthPrefixedRecord.Read(data, scan);
        _records.Add(run);

        if (stringPool.IsEmpty)
        {
          // The string-pool decoder consumes the length-prefixed body, without its length prefix or closing 0A byte.
          stringPool = IsStringPoolRecord(run)
            ? new ReadOnlyMemory<byte>(data, scan + run.NumberOfLengthBytes, run.Payload.Length - run.NumberOfLengthBytes - 1)
            : ExtractWrappedStringPool(run);
        }

        scan = nextOffset;
      }

      return (scan, stringPool);
    }

    /// <summary>Extracts a string pool following another property set without changing the original record.</summary>
    static ReadOnlyMemory<byte> ExtractWrappedStringPool(VariableLengthPrefixedRecord run)
    {
      var payload = run.Payload.Span;
      if (payload.Length <= run.NumberOfLengthBytes + 1)
        return ReadOnlyMemory<byte>.Empty;

      var body = payload.Slice(run.NumberOfLengthBytes, payload.Length - run.NumberOfLengthBytes - 1);
      ReadOnlySpan<byte> systemPrefix = [0x01, 0x0B, (byte)'S', (byte)'Y', (byte)'S', (byte)'T', (byte)'E', (byte)'M', 0x03, 0x00, 0x8E, 0x02, 0x01];
      ReadOnlySpan<byte> cellReferencePrefix = "\x01\x2D_Storage_Cell_Ref_Data_\x05\x01"u8;
      int position;
      if (body.StartsWith(systemPrefix))
      {
        position = systemPrefix.Length;
      }
      else if (body.StartsWith(cellReferencePrefix))
      {
        position = cellReferencePrefix.Length;
        if (!TryReadSpanVariableInteger(body, ref position, out uint length) || position >= body.Length ||
            body[position++] != 0 || length > (uint)(body.Length - position))
          throw new InvalidDataException($"The cell-reference property at offset {run.Offset:X} has an invalid length or separator.");
        position += (int)length;
      }
      else
      {
        return ReadOnlyMemory<byte>.Empty;
      }

      // The properties of the SYSTEM set differ between projects: some hold a single flag, others a book name, a
      // sheet name and a format. The pool is therefore searched behind the set introducer rather than expected at a
      // fixed place; the introducer also demands the two bytes that announce the kind of the string set, so a name
      // mentioned in another property cannot be mistaken for the pool.
      var poolStart = body[position..].IndexOf(StringPoolIntroducer);
      if (poolStart < 0)
        return ReadOnlyMemory<byte>.Empty;

      // The set list's leading 01 precedes the first set, so supply it to the standalone-pool decoder.
      position += poolStart;
      var pool = new byte[1 + body.Length - position];
      pool[0] = 0x01;
      body[position..].CopyTo(pool.AsSpan(1));
      return pool;
    }

    /// <summary>The bytes that introduce the string set in a list of property sets: the name of the set and the two
    /// bytes that announce the kind of its content.</summary>
    static ReadOnlySpan<byte> StringPoolIntroducer => "\x23_MSER_STRINGS_PSET\x05\x01"u8;

    /// <summary>Checks whether the record behind a value block is the string pool of a text/numeric column.</summary>
    /// <param name="run">The variable-length-prefixed record behind the value block.</param>
    /// <returns>True when the body of the record is the property set that names itself <c>_MSER_STRINGS_PSET</c>.</returns>
    /// <remarks>
    /// <see cref="ReadStringPool"/> validates the very same introducer, so a record recognized here is never
    /// rejected there for its name. Records that hold anything else - the empty record, the record <c>01 00</c>, or
    /// a property set of another name - carry no pool.
    /// </remarks>
    static bool IsStringPoolRecord(VariableLengthPrefixedRecord run)
    {
      var body = run.Payload.Span;
      if (body.Length <= run.NumberOfLengthBytes + 1)
        return false;

      var content = body.Slice(run.NumberOfLengthBytes, body.Length - run.NumberOfLengthBytes - 1);
      return content.Length >= 2 + StringPoolName.Length && content[0] == 0x01 && content[1] == 0x23 &&
             content.Slice(2, StringPoolName.Length).SequenceEqual(StringPoolName);
    }

    /// <summary>The name the string pool of a text/numeric column announces itself by.</summary>
    static ReadOnlySpan<byte> StringPoolName => "_MSER_STRINGS_PSET"u8;

    /// <summary>Reads a parent record together with its child records and returns it.</summary>
    ParentRecord ReadParentTLVRecord(byte[] data, int offset, bool oldSheetNamePrefix = false)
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
      var behindBreaker = false;
      while (startOfChildren < payloadEndOffset)
      {
        // The run of child records is interrupted by the two byte breakers C0 FF, C1 FF and BF BF.
        // TODO: find out whether these breakers are markers or placeholders
        if (IsTwoByteBreaker(data, startOfChildren))
        {
          children.Add(new TwoByteBreakerRecord { Offset = startOfChildren, Payload = new ReadOnlyMemory<byte>(data, startOfChildren, 2) });
          startOfChildren += 2;
          behindBreaker = true;
          continue;
        }

        // Directly behind a breaker there can stand a run of bytes that is introduced by its own byte count.
        if (behindBreaker && TryReadByteCountedRun(data, startOfChildren, payloadEndOffset, out var byteRun))
        {
          children.Add(byteRun);
          startOfChildren = byteRun.NextOffset;
          continue;
        }

        behindBreaker = false;

        // A few projects write a child whose tag does not fit into one byte: the tags C0 and C1 are followed by a
        // second tag byte and a one byte length, e.g. C0 35 02 5F 41 for the name _A in front of the descriptor of
        // the dataset A250. Nothing else is known about these records, so they are only framed by their length and
        // kept as an unknown region. The run is resumed behind them only when the bytes behind them are the
        // beginning of the next child, so an opaque region is never mistaken for such a record.
        if (data[startOfChildren] is >= 0xC0 and <= 0xC3 && startOfChildren + 3 < payloadEndOffset)
        {
          int framedLength = 3 + data[startOfChildren + 2];
          int behindFramed = startOfChildren + framedLength;
          if (behindFramed <= payloadEndOffset &&
              (behindFramed == payloadEndOffset || IsValidTLVTag(data[behindFramed])))
          {
            children.Add(new UnknownRegionRecord { Offset = startOfChildren, Payload = new ReadOnlyMemory<byte>(data, startOfChildren, framedLength) });
            startOfChildren = behindFramed;
            continue;
          }
        }

        if (!IsValidTLVTag(data[startOfChildren]))
          break;

        var child = CreateTLVRecord(data, startOfChildren, byte.MaxValue);
        if (child.NextOffset > payloadEndOffset)
        {
          // In 4.3380 the sheet-name prefix ends at the parent boundary, with its final 00 outside it.
          if (oldSheetNamePrefix && payloadEndOffset - startOfChildren == 5 &&
              data.AsSpan(startOfChildren, 5).SequenceEqual(new byte[] { 0x94, 0x04, 0xff, 0xff, 0x01 }) &&
              child.NextOffset == payloadEndOffset + 1 && data[payloadEndOffset] == 0x00)
            break;
          throw new InvalidDataException($"The child TLV record at offset {child.Offset:X} of the parent TLV record at offset {offset:X} reaches behind the parent record.");
        }

        children.Add(child);
        startOfChildren = child.NextOffset;
      }
      if (startOfChildren < payloadEndOffset)
      {
        var tail = new UnknownRegionRecord { Offset = startOfChildren, Payload = new ReadOnlyMemory<byte>(data, startOfChildren, payloadEndOffset - startOfChildren) };
        children.Add(tail);
      }

      var parentRecord = new ParentRecord { Offset = offset, Tag = tag, DeclaredLength = (int)declaredLength, Payload = payload, SubHeader = subheader, ContentEnd = payloadEndOffset, Children = children };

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

      var result = new ValueBlockRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, walkedEnd - offset), Item = descriptor, ItemCount = itemCount };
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
                    for (var i = 0u; i < storedReferences; ++i)
                    {
                      if (!TryReadVariableInteger(data, ref position, out _))
                        throw new InvalidDataException($"The string references of the value block at offset {blockOffset:X} contain an invalid variable-length integer.");
                    }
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
                // A standalone numeric blank uses the same marker as a repeated blank run.
                if (data[position] == 0x65)
                  ++position;
                else
                  SkipCompactDouble(data, ref position, blockOffset);
                ++rows;
              }
              else if (data[position] == 0x01 && data[position + 1] == 0x00)
              {
                position += 2;
                if (!TryReadVariableInteger(data, ref position, out _))
                  throw new InvalidDataException($"The string reference of the value block at offset {blockOffset:X} is not a valid variable-length integer.");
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

      // Zero has its own marker and carries no IEEE 754 bytes.
      if (marker == 0x64)
        return;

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
    /// is the run of child records of the parent record in front of the envelope: the width record announces how many
    /// bytes an element occupies, and a record in front of it announces the base type and the sub type of the dataset.
    /// The three-byte integer width form ending in 00 08 announces an unsigned type.
    /// </remarks>
    ValueBlockItemDescriptor GetItemDescriptor(ParentRecord parent)
    {
      var children = parent.Children;

      // The width record is located through the name record of the dataset, which announces the number of width
      // bytes by its own tag: the tag of the width record itself is not fixed, and the record can hold further
      // properties in front of the width, see FindDatasetRecords.
      var records = FindDatasetRecords(children);
      if (records is null)
        return ValueBlockItemDescriptor.Unknown;

      var widthIndex = records.WidthIndex;
      var widthPayload = records.WidthBytes;
      var width = widthPayload[0];
      var isUnsigned = widthPayload.Length == 3 && widthPayload[1] == 0 && widthPayload[2] == 8 && width is 1 or 2 or 4;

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
    ValueBlockItemDescriptor ClassifyItemType(int baseType, int subType, int width, bool isUnsigned)
    {
      var itemType = ValueBlockItemType.Unknown;

      if (width == 8 && ((baseType == 0x01 || baseType == 0x10) && subType >= 0x40 && subType <= 0x6F ||
          FormatVersion == "4.3380" && baseType == 0x01 && subType == 0x70))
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
          _records.Add(new WindowSectionTerminatorRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, DataColumnSectionTerminator.Length) });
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
      // Only commit a prefix after complete entries lead directly to the ordinary header.
      int prefixEnd = FindNoteSectionPrefixEnd(data, offset);
      if (prefixEnd > offset)
      {
        _records.Add(new UnknownRegionRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, prefixEnd - offset) });
        offset = prefixEnd;
      }

      RequireBytes(data, offset, NoteSectionHeader, "header of the note and folder section");
      _records.Add(new NoteSectionHeaderRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, NoteSectionHeader.Length) });
      offset += NoteSectionHeader.Length;

      // Any additional separator runs stand between the fixed header and the first notes or results-log entry.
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
      _records.Add(new NoteSectionTerminatorRecord { Offset = behindResultsLog, Payload = new ReadOnlyMemory<byte>(data, behindResultsLog, NoteSectionTerminator.Length) });

      ReadProjectTree(data, behindResultsLog + NoteSectionTerminator.Length);
    }

    /// <summary>Finds the end of a bounded sequence of named eight-byte values immediately before the note header.</summary>
    static int FindNoteSectionPrefixEnd(byte[] data, int offset)
    {
      if (offset < 0 || offset > data.Length)
        return offset;

      int position = offset;
      int limit = offset + Math.Min(data.Length - offset, MaxNoteSectionPrefixLength);
      while (position < limit)
      {
        int nameStart = position;
        while (position < limit && (data[position] is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' ||
                                    position > nameStart && data[position] == (byte)'_'))
          ++position;
        int nameLength = position - nameStart;
        if (nameLength == 0 || nameLength > 64 || limit - position < 10 || data[position] != 0x0A || data[position + 9] != 0x0A)
          return offset;
        position += 10;
        if (data.Length - position >= NoteSectionHeader.Length && data.AsSpan(position, NoteSectionHeader.Length).SequenceEqual(NoteSectionHeader))
          return position;
      }
      return offset;
    }

    /// <summary>Tells whether the record at the given offset is the description of the entry in the results log.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset of the tag of the description.</param>
    /// <remarks>Results-log descriptions start with <c>0x9D</c> or with the framing for a compressed log.
    /// The payload of a note description starts with <c>0x01</c>.</remarks>
    static bool IsResultsLogDescription(byte[] data, int offset)
    {
      if (!(offset + 2 < data.Length) || data[offset] != 0x80)
        return false;

      var position = offset + 1;
      return TryReadVariableInteger(data, ref position, out var declaredLength) && declaredLength >= 2 &&
          declaredLength <= data.Length - position &&
          (data[position] == 0x9d || IsCompressedResultsLogDescription(data.AsSpan(position, (int)declaredLength)));
    }

    static bool IsCompressedResultsLogDescription(ReadOnlySpan<byte> payload) =>
        payload.Length == 0x16 && payload.StartsWith((ReadOnlySpan<byte>)[0x98, 0x01, 0x01, 0x81, 0x10]) && payload[^1] == 0xb5;

    /// <summary>Reads one notes entry: its description, its name, its text and the block that closes the entry.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <param name="offset">The offset of the tag of the notes description.</param>
    /// <returns>The offset directly behind the block that closes the entry.</returns>
    /// <remarks>
    /// <para>
    /// A notes description carries neither its name nor its text: the declared length of the description ends one
    /// byte before the name record, and the tag byte of that name record (<c>0x93</c>, <c>0x96</c>, or <c>0xB5</c>) is the last
    /// byte the declared length counts, just like the length byte of a <see cref="ParentRecord"/> counts one byte
    /// more than its payload. Behind the description stand the name record <c>&lt;93|96|B5&gt; &lt;length&gt;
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
      if (!(nameTag is 0x93 or 0x96 or 0xB5))
        throw new InvalidDataException($"The notes description at offset {offset:X} does not carry the name record 93, 96 or B5 at offset {nameTagOffset:X}, but {nameTag:X2}.");

      var name = ReadNulTerminatedRun(data, nameTagOffset + 1, "name of the notes window at offset " + offset.ToString("X"));
      var text = ReadNulTerminatedRun(data, name.NextOffset, "text of the notes window at offset " + offset.ToString("X"));

      // The block that closes the entry is not framed by a length; it is recognized by its first and its last bytes.
      var blockOffset = text.NextOffset;
      if (!(blockOffset + NoteEntryBlockLength <= data.Length))
        throw new InvalidDataException($"The block behind the text of the notes window at offset {offset:X} is truncated.");

      if (!(data[blockOffset] == 0x3d && data[blockOffset + NoteEntryBlockLength - 2] == 0x00 && data[blockOffset + NoteEntryBlockLength - 1] == 0x0a))
        throw new InvalidDataException($"The block behind the text of the notes window at offset {offset:X} does not start with 3D and is not closed by 00 0A.");

      var endOffset = blockOffset + NoteEntryBlockLength;
      var noteRecord = new NoteRecord { Offset = offset, Tag = tag, Payload = new ReadOnlyMemory<byte>(data, offset, endOffset - offset), Name = name.Value, Text = text.Value };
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
    /// starts with <c>9D</c> and ends with <c>B5</c> in 4.3683 or <c>A5</c> in 4.3380, holding two identical 8 byte
    /// identifiers of the project in all but three of the 247 projects of the newer fixture corpus. Behind the
    /// description stand the name and the text; both have no record tag of their own and are framed by their byte
    /// count, including the terminating zero byte, and a single <c>0A</c> byte. The name is <c>ResultsLog</c> in every project of the
    /// fixture corpus, and its text is empty there.
    /// </para>
    /// <para>The compressed variant uses a different description and a 32-bit length followed by <c>0A</c>,
    /// the decompressed length and raw LZ4 bytes, and a final <c>0A</c>.</para>
    /// </remarks>
    /// <exception cref="InvalidDataException">The description is truncated, has an unexpected start or end marker,
    /// or the name and the text behind it do not have the described shape.</exception>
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
      if (declaredLength > data.Length - payloadOffset)
        throw new InvalidDataException($"The results log entry at offset {offset:X} reaches behind the end of the file.");
      var payloadEndOffset = payloadOffset + (int)declaredLength;

      var expectedEnd = FormatVersion == "4.3380" ? (byte)0xa5 : (byte)0xb5;
      bool compressed = IsCompressedResultsLogDescription(data.AsSpan(payloadOffset, (int)declaredLength));
      if (!compressed && !(data[payloadOffset] == 0x9d && data[payloadEndOffset - 1] == expectedEnd))
        throw new InvalidDataException($"The description of the results log entry at offset {offset:X} does not start with 9D and end with {expectedEnd:X2}.");

      var name = ReadNulTerminatedRun(data, payloadEndOffset, "name of the results log entry at offset " + offset.ToString("X"));
      if (!(name.Value == "ResultsLog"))
        throw new InvalidDataException($"The entry at offset {offset:X} is not the entry of the results log, but the entry \"{name.Value}\".");

      var text = compressed ? ReadCompressedResultsLogText(data, name.NextOffset) :
          ReadNulTerminatedRun(data, name.NextOffset, "text of the results log entry at offset " + offset.ToString("X"));

      _records.Add(new ResultsLogRecord { Offset = offset, Tag = tag, Payload = new ReadOnlyMemory<byte>(data, offset, text.NextOffset - offset), Name = name.Value, Text = text.Value });
      return text.NextOffset;
    }

    static (string Value, int NextOffset) ReadCompressedResultsLogText(byte[] data, int offset)
    {
      if (data.Length - offset < 10 || data[offset + 4] != 0x0a)
        throw new InvalidDataException($"The compressed results log at offset {offset:X} has an invalid length header.");
      int body = offset + 5;
      uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
      if (length <= 4 || length >= data.Length - body || data[body + (int)length] != 0x0a)
        throw new InvalidDataException($"The compressed results log at offset {offset:X} has an invalid body boundary.");

      uint decodedLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(body, 4));
      var decoded = DecodeLz4(data.AsSpan(body + 4, (int)length - 4), decodedLength, $"results log at offset {offset:X}");
      if (decoded.Length == 0 || decoded[^1] != 0)
        throw new InvalidDataException($"The compressed results log at offset {offset:X} has no NUL terminator.");
      return (Encoding.UTF8.GetString(decoded.AsSpan(0, decoded.Length - 1)), body + (int)length + 1);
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

      var tree = new ProjectTreeRecord { Offset = offset, Length = endOffset - offset, Payload = new ReadOnlyMemory<byte>(data, offset, endOffset - offset), DeclaredLength = (int)declaredLength };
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


    /// <summary>Scans gaps for candidate parent records and preserves the remaining bytes as unknown regions.</summary>
    /// <param name="data">The source data containing the parsed regions.</param>
    public void FillUpWithUnknownRegionRecords(byte[] data)
    {
      ArgumentNullException.ThrowIfNull(data);
      var gaps = new List<(int Offset, int Length)>();
      int currentStart = 0;
      foreach (var record in _records)
      {
        if (record.Offset > currentStart)
          gaps.Add((currentStart, record.Offset - currentStart));
        currentStart = Math.Max(currentStart, record.NextOffset);
      }
      if (currentStart < data.Length)
        gaps.Add((currentStart, data.Length - currentStart));

      foreach (var (offset, length) in gaps)
        FillUpUnknownRegion(data, offset, length);
    }

    /// <summary>Inserts candidate parents and unknown regions for an unoccupied span, in file order.</summary>
    public void FillUpUnknownRegion(byte[] data, int offset, int length)
    {
      ArgumentNullException.ThrowIfNull(data);
      if (offset < 0 || offset > data.Length)
        throw new ArgumentOutOfRangeException(nameof(offset));
      if (length < 0 || length > data.Length - offset)
        throw new ArgumentOutOfRangeException(nameof(length));
      if (length == 0)
        return;

      int end = offset + length;
      int insertIndex = 0;
      while (insertIndex < _records.Count && _records[insertIndex].Offset < offset)
      {
        if (_records[insertIndex].NextOffset > offset)
          throw new ArgumentException("The region overlaps an existing record.", nameof(offset));
        ++insertIndex;
      }
      if (insertIndex < _records.Count && _records[insertIndex].Offset < end)
        throw new ArgumentException("The region overlaps an existing record.", nameof(length));

      var additions = new List<IRecord>();
      int unknownStart = offset;
      for (int position = offset; position < end;)
      {
        if (TryReadCandidateParent(data, position, end, out var parent))
        {
          if (position > unknownStart)
            additions.Add(new UnknownRegionRecord { Offset = unknownStart, Payload = new ReadOnlyMemory<byte>(data, unknownStart, position - unknownStart) });
          additions.Add(parent);
          position = parent.NextOffset;
          unknownStart = position;
        }
        else
        {
          ++position;
        }
      }
      if (unknownStart < end)
        additions.Add(new UnknownRegionRecord { Offset = unknownStart, Payload = new ReadOnlyMemory<byte>(data, unknownStart, end - unknownStart) });
      _records.InsertRange(insertIndex, additions);
    }

    /// <summary>Tests whether a span starts with a bounded parent candidate containing at least two children.</summary>
    public bool IsValidParentTLVRecord(byte[] data, int offset, int length)
    {
      ArgumentNullException.ThrowIfNull(data);
      if (offset < 0 || offset > data.Length)
        throw new ArgumentOutOfRangeException(nameof(offset));
      if (length < 0 || length > data.Length - offset)
        throw new ArgumentOutOfRangeException(nameof(length));
      return TryReadCandidateParent(data, offset, offset + length, out _);
    }

    /// <summary>Reads a heuristic candidate without crossing the unrecognized span or trusting its length fields.</summary>
    private static bool TryReadCandidateParent(byte[] data, int offset, int end, [NotNullWhen(true)] out ParentRecord? parent)
    {
      parent = null;
      if (end - offset < 2 || data[offset] != 0x80)
        return false;

      // The declared parent length counts one byte more than its content, regardless of prefix width.
      int position = offset + 1;
      uint declaredLength = 0;
      bool complete = false;
      for (int i = 0; i < 5 && position < end; ++i)
      {
        byte current = data[position++];
        if (i == 4 && (current & 0xF0) != 0)
          return false;
        declaredLength |= (uint)(current & 0x7F) << (7 * i);
        if ((current & 0x80) == 0)
        {
          complete = true;
          break;
        }
      }
      if (!complete || declaredLength < 4 || declaredLength - 1 > (uint)(end - position))
        return false;

      int payloadOffset = position;
      int payloadEnd = position + (int)(declaredLength - 1);
      int subHeaderLength = 0;
      if (!IsValidTLVTag(data[position]))
      {
        int count = data[position];
        if (count < 1 || count + 1 > payloadEnd - position)
          return false;
        subHeaderLength = count + 1;
        position += subHeaderLength;
      }

      var children = new List<IRecord>();
      int childCount = 0;
      bool behindBreaker = false;
      while (position < payloadEnd)
      {
        // The run of child records is interrupted by the two byte breakers C0 FF, C1 FF and BF BF, behind which
        // there can stand another breaker, a byte-counted run, or an ordinary child record.
        if (IsTwoByteBreaker(data, position))
        {
          children.Add(new TwoByteBreakerRecord { Offset = position, Payload = new ReadOnlyMemory<byte>(data, position, 2) });
          position += 2;
          behindBreaker = true;
          continue;
        }
        if (behindBreaker && TryReadByteCountedRun(data, position, payloadEnd, out var byteRun))
        {
          children.Add(byteRun);
          position = byteRun.NextOffset;
          continue;
        }
        behindBreaker = false;

        if (payloadEnd - position < 2 || !IsValidTLVTag(data[position]) || data[position + 1] > payloadEnd - position - 2)
          break;
        int childLength = data[position + 1];
        children.Add(new TLVRecord { Offset = position, Tag = data[position], Payload = new ReadOnlyMemory<byte>(data, position + 2, childLength) });
        position += 2 + childLength;
        ++childCount;
      }
      if (childCount < 2)
        return false;
      if (position < payloadEnd)
        children.Add(new UnknownRegionRecord { Offset = position, Payload = new ReadOnlyMemory<byte>(data, position, payloadEnd - position) });

      parent = new ParentRecord
      {
        Offset = offset,
        Tag = data[offset],
        DeclaredLength = (int)declaredLength,
        Payload = new ReadOnlyMemory<byte>(data, payloadOffset, payloadEnd - payloadOffset),
        SubHeader = new ReadOnlyMemory<byte>(data, payloadOffset, subHeaderLength),
        ContentEnd = payloadEnd,
        Children = children
      };
      return true;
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
        if (i == 4 && current > 0x0f)
          return false;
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
      /// <summary>A signed 32-bit integer.</summary>
      Int32,
      /// <summary>An unsigned 32-bit integer.</summary>
      UInt32,
      /// <summary>A signed 16-bit integer.</summary>
      Int16,
      /// <summary>An unsigned 16-bit integer.</summary>
      UInt16,
      /// <summary>A signed 8-bit integer.</summary>
      SByte,
      /// <summary>An unsigned 8-bit integer.</summary>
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
      /// <summary>Gets a compact view of the descriptor for the debugger.</summary>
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





    #endregion
  }
}
