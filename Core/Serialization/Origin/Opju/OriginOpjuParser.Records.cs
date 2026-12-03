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
using System.Text;

namespace Altaxo.Serialization.Origin.Opju
{
  public partial class OriginOpjuParser
  {
    /// <summary>Common base record for parsed data from an OPJU project file.</summary>
    public abstract record IRecord
    {
      /// <summary>Gets the byte offset from the beginning of the file.</summary>
      public required int Offset { get; init; }

      /// <summary>
      /// The offset of the next record.
      /// </summary>
      public abstract int NextOffset { get; }

      /// <summary>Gets the raw bytes represented by this record.</summary>
      public required ReadOnlyMemory<byte> Payload { get; init; }

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public virtual void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: {IntermediateDump} {BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");

        if (Payload.Length > 16)
        {
          for (int i = 16; i < Payload.Length; i += 16)
          {
            var length = Math.Min(16, Payload.Length - i);
            writer.WriteLine($"          {Offset + i:X8}: {BitConverter.ToString(Payload.Span.Slice(i, length).ToArray()).Replace('-', ' ')}");
          }
        }
      }

      /// <summary>Writes the record payload to the specified writer as offset-prefixed hexadecimal bytes.</summary>
      /// <param name="writer">The writer that receives the payload dump.</param>
      public virtual void DumpPayload(TextWriter writer)
      {
        for (int i = 0; i < Payload.Length; i += 16)
        {
          var length = Math.Min(16, Payload.Length - i);
          writer.WriteLine($"          {Offset + i:X8}: {BitConverter.ToString(Payload.Span.Slice(i, length).ToArray()).Replace('-', ' ')}");
        }
      }

      /// <summary>
      /// Gets a descriptions string for this record (name, sometimes tag length etc.)
      /// </summary>
      public virtual string IntermediateDump => this.GetType().Name;

    }

    /// <summary>A candidate length-prefixed value in the project stream.</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record TLVRecord : IRecord
    {
      /// <summary>Gets the tag byte that identifies this TLV record.</summary>
      public required byte Tag { get; init; }

      /// <summary>Gets a one-line view of the tag, length and first payload bytes for the debugger.</summary>
      private string DebuggerDisplay => $"TLV Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, C={Text ?? BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 16)].ToArray()).Replace('-', ' ')}";

      /// <summary>Gets the payload as ASCII text when every byte is printable; otherwise, null.</summary>
      public string Text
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
      public override int NextOffset => Offset + 2 + Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer for debugging and for the AI.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.Write($"{Offset:X8}: TLV Tag={Tag:X2} Content={BitConverter.ToString(Payload.Span[..Payload.Length].ToArray()).Replace('-', ' ')}");

        if (Text is not null)
          writer.Write($" (\"{Text}\")");
        writer.WriteLine();
      }
    }

    /// <summary>A region that could not be interpreted as candidate value records.</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record UnknownRegionRecord : IRecord
    {
      /// <summary>Gets a one-line view of the length and first payload bytes for the debugger.</summary>
      private string DebuggerDisplay => $"{this.GetType().Name} Offs={Offset:X}, L={Payload.Length:X}, C={BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 8)].ToArray()).Replace('-', ' ')}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;
    }

    /// <summary>A separator region containing the 0x0A record marker.</summary>
    public record Separator000ARecord : UnknownRegionRecord
    {
    }

    /// <summary>A region consisting of zero-byte filler.</summary>
    public record ZeroBytesFillerRecord : UnknownRegionRecord
    {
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
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record ValueBlockRecord() : IRecord
    {
      /// <summary>Gets the descriptor for values stored in the block.</summary>
      public required ValueBlockItemDescriptor Item { get; init; }
      /// <summary>Gets the number of items stored in the block.</summary>
      public required uint ItemCount { get; init; }

      /// <summary>Gets a one-line view of the item type and the item count for the debugger.</summary>
      private string DebuggerDisplay => $"VALUEBLOCK Offs={Offset:X}, L={Payload.Length:X}, Items={Item.ItemType}, Count={ItemCount}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: VALUEBLOCK Items={Item.ItemType} Count={ItemCount} Length={Payload.Length:X} Content=");
        DumpPayload(writer);
      }
    }

    /// <summary>The project header bytes preceding the sequential body records.</summary>
    public record ProjectHeaderRecord : UnknownRegionRecord
    {

    }

    /// <summary>The record containing the absolute offset of the preview-image table.</summary>
    public record ImageTableOffsetRecord : UnknownRegionRecord
    {

    }

    /// <summary>
    /// The index that lists the preview images of the project.
    /// </summary>
    /// <remarks>
    /// The record holds the whole table: the 16 byte header with the number of images and the byte count of the
    /// entries, followed by one 16 byte entry per image. The images themselves do not stand inside the table; they
    /// are reported as <see cref="PngRecord"/>.
    /// </remarks>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record ImageTableRecord : IRecord
    {
      /// <summary>Gets the number of preview images listed in the table.</summary>
      public required int ImageCount { get; init; }

      /// <summary>Gets a one-line view of the image count and the length for the debugger.</summary>
      private string DebuggerDisplay => $"IMGTBL Offs={Offset:X}, L={Payload.Length:X}, Images={ImageCount}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;

      /// <summary>Gets the length of the image table in bytes.</summary>
      public int Length => Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: IMGTBL Images={ImageCount} Length={Payload.Length:X} Content={BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");
      }
    }

    /// <summary>
    /// A PNG image stored in the project, located by an entry of the image table.
    /// </summary>
    /// <remarks>
    /// The payload is a complete PNG image from its signature to the end of its IEND chunk, so it can be written
    /// to a file as it is.
    /// </remarks>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record PngRecord() : IRecord
    {
      /// <summary>Gets a one-line view of the length of the image for the debugger.</summary>
      private string DebuggerDisplay => $"PNG Offs={Offset:X}, L={Payload.Length:X}";

      /// <summary>Gets the length of the image in bytes.</summary>
      public int Length => Payload.Length;

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: PNG Length={Payload.Length:X} Content={BitConverter.ToString(Payload.Span[..Math.Min(16, Payload.Length)].ToArray()).Replace('-', ' ')}");
      }
    }



    /// <summary>
    /// Represents a record whose length is stored as a 32-bit integer. The record has the shape
    /// <c>&lt;int32-length&gt; 0x0A &lt;length&gt; x bytes 0x0A</c>.
    /// When the length is 0, the record is <c>00 00 00 00 0A</c> without a trailing <c>0x0A</c>.
    /// </summary>
    public record Int32LengthRecord : IRecord
    {
      /// <summary>Gets the length of the complete record in bytes.</summary>
      public required int Length { get; init; }

      /// <summary>Gets a one-line view of the length and first payload bytes for the debugger.</summary>
      private string DebuggerDisplay => $"ILB Offs={Offset:X}, L={Length:X}, C={BitConverter.ToString(Payload.Span[..Math.Min(Payload.Length, 8)].ToArray()).Replace('-', ' ')}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Length;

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
    /// <see cref="WindowRecord.Read"/> instead: its length byte counts its content exactly.
    /// </para>
    /// </remarks>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record ParentRecord() : TLVRecord
    {
      /// <summary>Gets the bytes between the length and the first child record.</summary>
      public required ReadOnlyMemory<byte> SubHeader { get; init; }

      /// <summary>Gets the offset immediately after the parent record's content.</summary>
      public required int ContentEnd { get; init; }

      /// <summary>Gets the child records and intervening byte regions in file order.</summary>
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
      /// <param name="data">The complete project bytes.</param>
      /// <param name="offset">The byte offset of the parent record.</param>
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
        List<IRecord> children = [];
        var startOfChildren = payloadOffset + subheader.Length;
        while (startOfChildren < payloadEndOffset)
        {
          if (data[startOfChildren] == 0xC0 && data[startOfChildren + 1] == 0xFF) // is this a 0xC0 0xFF marker or placeholder?
          {
            // TODO: find out if 0xC0 0xFF is either a marker or a placeholder
            // for now we just skip it and continue with the next child record
            children.Add(new UnknownRegionRecord { Offset = startOfChildren, Payload = new ReadOnlyMemory<byte>(data, startOfChildren, 2) });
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
          var tail = new UnknownRegionRecord { Offset = startOfChildren, Payload = new ReadOnlyMemory<byte>(data, startOfChildren, payloadEndOffset - startOfChildren) };
          children.Add(tail);
        }

        return (offset, tag, payload, subheader, payloadEndOffset, children);
      }

      /// <summary>Reads a parent record and its child records at the specified file offset.</summary>
      /// <param name="data">The complete project bytes.</param>
      /// <param name="offset">The byte offset of the parent record.</param>
      /// <returns>The parsed parent record.</returns>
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
    /// The child records are nested: they are held by the <c>Children</c> property and are not entries of the record list,
    /// so that the list stays an exact partition of the body.
    /// </para>
    /// </remarks>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record WindowRecord() : ParentRecord
    {
      /// <summary>Gets the name decoded from the window description.</summary>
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

      /// <summary>Reads a window description and its child records at the specified file offset.</summary>
      /// <param name="data">The complete project bytes.</param>
      /// <param name="offset">The byte offset of the window description.</param>
      /// <returns>The parsed window record.</returns>
      public new static WindowRecord Read(byte[] data, int offset)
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

    /// <summary>A record that carries the name of a sheet of a worksheet.</summary>
    public record SheetNameRecord : IRecord
    {
      /// <summary>Gets the length of the complete record in bytes.</summary>
      public required int Length { get; init; }

      /// <summary>Gets the name of the window that owns the sheet.</summary>
      public required string WindowName { get; init; }
      /// <summary>Gets the one-based sheet number.</summary>
      public required int SheetNumber { get; init; }

      /// <summary>Gets the number of columns announced for the sheet.</summary>
      public required int ColumnCount { get; init; }
      /// <summary>Gets the name of the sheet.</summary>
      public required string Name { get; init; }

      /// <summary>Gets a one-line view of the sheet name for the debugger.</summary>
      private string DebuggerDisplay => $"SHEETNAME Offs={Offset:X}, Window={WindowName}, Sheet={SheetNumber}, Columns={ColumnCount}, Name={Name}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: SHEETNAME Window={WindowName} Sheet={SheetNumber} Columns={ColumnCount} Name=\"{Name}\"");
      }
    }

    /// <summary>
    /// Record that is defined by a preceding integer of variable length that designates the number of bytes of the following block, and
    /// a 0x0A after the block
    /// </summary>

    public record VariableLengthPrefixedRecord : UnknownRegionRecord
    {
      /// <summary>Gets the number of bytes occupied by the variable-length prefix.</summary>
      public int NumberOfLengthBytes { get; init; }

      /// <summary>Reads a length-prefixed record at the specified offset.</summary>
      /// <param name="data">The complete project bytes.</param>
      /// <param name="offset">The byte offset of the length prefix.</param>
      /// <returns>The parsed record and the offset immediately after it.</returns>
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
          return (new VariableLengthPrefixedRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, 1), NumberOfLengthBytes = 1 }, offset + 1);
        }
        else
        {

          if (!(data[position + length] == 0x0A))
            throw new InvalidDataException($"The variable run length record at offset {offset:X} is not closed by 0A.");
          return (new VariableLengthPrefixedRecord { Offset = offset, Payload = new ReadOnlyMemory<byte>(data, offset, (int)(position - offset + length + 1)), NumberOfLengthBytes = numberOfLengthBytes }, position + (int)length + 1);
        }
      }

      /// <summary>
      /// Gets the text that is represented by the bytes of the record, excluding the length prefix and the closing 0x0A.
      /// </summary>

      public string Text
      {
        get
        {
          if (Payload.Span.Length <= NumberOfLengthBytes)
            return string.Empty;

          var bytes = Payload.Span.Slice(NumberOfLengthBytes, Payload.Span.Length - NumberOfLengthBytes - 1);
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
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public sealed record NoteRecord : IRecord
    {
      /// <summary>Gets the tag byte that identifies the note entry.</summary>
      public required byte Tag { get; init; }

      /// <summary>Gets the name of the notes window.</summary>
      public required string Name { get; init; }

      /// <summary>Gets the text content of the notes window.</summary>
      public required string Text { get; init; }

      /// <summary>Gets a one-line view of the notes name for the debugger.</summary>
      private string DebuggerDisplay => $"NOTE Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, Name={Name}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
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
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record ResultsLogRecord : IRecord
    {
      /// <summary>Gets the tag byte that identifies the results-log entry.</summary>
      public required byte Tag { get; init; }

      /// <summary>Gets the name of the results-log entry.</summary>
      public required string Name { get; init; }

      /// <summary>Gets the text content of the results-log entry.</summary>
      public required string Text { get; init; }

      /// <summary>Gets a one-line view of the entry name for the debugger.</summary>
      private string DebuggerDisplay => $"RESULTSLOG Offs={Offset:X}, Tag={Tag:X2}, L={Payload.Length:X2}, Name={Name}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Payload.Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
      {
        writer.WriteLine($"{Offset:X8}: RESULTSLOG Tag={Tag:X2} Length={Payload.Length:X2} Name=\"{Name}\" Text=\"{Text}\"");
      }
    }

    /// <summary>
    /// The bytes that start window section (00 00 00 00 00 0A 00)
    /// </summary>
    public record WindowSectionHeaderRecord : UnknownRegionRecord;

    /// <summary>
    /// The bytes that close the window section (00 00 00 00 00 0A 00)
    /// </summary>
    public record WindowSectionTerminatorRecord : UnknownRegionRecord;


    /// <summary>
    /// The bytes that start the note and folder section (00 0A 00 00 00 00 0A 00)
    /// </summary>
    public record NoteSectionHeaderRecord : UnknownRegionRecord;

    /// <summary>
    /// The bytes that close the note and folder section (00 00 00 00 00 00 0A 00)
    /// </summary>
    public record NoteSectionTerminatorRecord : UnknownRegionRecord;

    /// <summary>
    /// The project tree: the block that names the folders of the project and the books, matrices, graphs and notes
    /// they hold, and therefore the place where the sheet names of the project are declared.
    /// </summary>
    /// <remarks>
    /// The record starts at the byte count of the block. Like the length byte of a <see cref="ParentRecord"/>, that
    /// byte count counts one byte more than the run behind it, so the block ends at <c>Offset + 1 + DeclaredLength</c>.
    /// The entries of the block are not read yet, so its bytes are kept as the payload of the record.
    /// </remarks>
    [System.Diagnostics.DebuggerDisplay("{DebuggerDisplay,nq}")]
    public record ProjectTreeRecord : IRecord
    {
      /// <summary>Gets the length of the complete tree block in bytes.</summary>
      public required int Length { get; init; }

      /// <summary>Gets the length value declared in the tree block.</summary>
      public required int DeclaredLength { get; init; }

      /// <summary>Gets a one-line view of the announced length for the debugger.</summary>
      private string DebuggerDisplay => $"TREE Offs={Offset:X}, L={Length:X}, Declared={DeclaredLength:X}";

      /// <inheritdoc/>
      public override int NextOffset => Offset + Length;

      /// <summary>
      /// Dumps the content to the specified writer.
      /// </summary>
      /// <param name="writer">The writer.</param>
      public override void Dump(TextWriter writer)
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

  }
}
