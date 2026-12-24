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

namespace Altaxo.Serialization.Origin.Opju
{
  public partial class OriginOpjuParser
  {
    // The marker introduces the counted name/comment field, but also occurs in other contexts; require a
    // markerless window description and validate the media object before adding an image to the model.
    bool IsImageWindowCandidate(byte[] data, WindowRecord window) =>
      ReadWindowKind(window) == WindowKind.Other && window.NextOffset < data.Length && data[window.NextOffset] == 0x8e;

    int ReadImageWindow(byte[] data, WindowRecord window, int end)
    {
      _records.Add(window);
      int position = window.NextOffset;
      if (position >= end || data[position] != 0x8e)
        throw new InvalidDataException($"The image window at offset {window.Offset:X} has no text field marker.");
      _records.Add(new UnknownRegionRecord { Offset = position, Payload = data.AsMemory(position, 1) });
      ++position;

      var (text, next) = VariableLengthPrefixedRecord.Read(data, position, end);
      _records.Add(text);
      position = next;
      // The following two counted property blocks include the image's original name and path.
      for (int i = 0; i < 2; ++i)
      {
        var (block, afterBlock) = VariableLengthPrefixedRecord.Read(data, position, end);
        _records.Add(block);
        position = afterBlock;
      }

      var page = ReadBoundedImageParent(data, position, end);
      if (!page.SubHeader.Span.SequenceEqual((ReadOnlySpan<byte>)[0x03, 0x00, 0x00, 0x1f]))
        throw new InvalidDataException($"The image window at offset {window.Offset:X} has an invalid page description.");
      position = page.NextOffset;
      RequireImageBytes(data, position, end, [0xb9, 0x01, 0x31, 0x0a, 0x00], "media page prefix");
      _records.Add(new UnknownRegionRecord { Offset = position, Payload = data.AsMemory(position, 5) });
      position += 5;
      var (properties, afterProperties) = VariableLengthPrefixedRecord.Read(data, position, end);
      _records.Add(properties);
      position = afterProperties;

      var media = ReadBoundedImageParent(data, position, end);
      if (!media.Children.OfType<TLVRecord>().Any(child => child.Payload.Span.SequenceEqual("__OMEDIA"u8)))
        throw new InvalidDataException($"The image window at offset {window.Offset:X} has no __OMEDIA object.");
      position = media.NextOffset;
      RequireImageBytes(data, position, end, [0xa9, 0x00], "media object separator");
      var separator = CreateTLVRecord(data, position);
      _records.Add(separator);
      position = separator.NextOffset;
      if (position >= end || data[position] != 0x80)
        throw new InvalidDataException($"The image media object at offset {media.Offset:X} has no page settings.");
      var settings = CreateTLVRecord(data, position);
      if (settings.NextOffset > end)
        throw new InvalidDataException($"The image page settings at offset {position:X} exceed the window area.");
      _records.Add(settings);
      position = settings.NextOffset;

      int compressedOffset = position;
      if (position >= end || data[position++] != 0x81 ||
          !TryReadVariableInteger(data, ref position, out uint decodedLength) ||
          !TryReadVariableInteger(data, ref position, out uint compressedLength) ||
          position > end || compressedLength == 0 || compressedLength > (uint)(end - position))
        throw new InvalidDataException($"The image media page at offset {compressedOffset:X} has invalid lengths.");
      var compressed = data.AsMemory(position, (int)compressedLength);
      position += (int)compressedLength;
      var record = new ImageMediaPageRecord
      {
        Offset = compressedOffset,
        Payload = data.AsMemory(compressedOffset, position - compressedOffset),
        UncompressedLength = decodedLength,
        CompressedData = compressed
      };
      _records.Add(record);
      var decoded = DecodeLz4(compressed.Span, decodedLength, $"image media page at offset {compressedOffset:X}");
      var png = ReadImageMediaPng(decoded, compressedOffset);

      // The observed media page is followed by three separator runs, two groups of page records, and six
      // fixed-length terminal records. Read each record at its declared boundary, never by scanning image bytes.
      ReadImageSeparator(data, ref position, end, 8);
      ReadImageSeparator(data, ref position, end, 5);
      ReadImageSeparator(data, ref position, end, 5);
      for (int group = 0; group < 2; ++group)
      {
        int count = 0;
        while (position < end && data[position] == 0x80)
        {
          int payload = position + 1;
          if (!TryReadVariableInteger(data, ref payload, out uint length) || payload + 2 > end ||
              data[payload] != 0x01 || data[payload + 1] != 0x11 || length < 3 || length - 1 > end - payload)
            break;
          var item = ReadParentTLVRecord(data, position);
          position = item.NextOffset;
          bool hasClosingA2 = item.Children.Count > 0 &&
              item.Children[^1] is ImplicitLengthTLVRecord closing && closing.Tag == 0xA2;
          if (!hasClosingA2)
          {
            RequireImageBytes(data, position, end, [0xa2], "media page record terminator");
            _records.Add(new UnknownRegionRecord { Offset = position, Payload = data.AsMemory(position, 1) });
            ++position;
          }
          ++count;
        }
        if (count == 0)
          throw new InvalidDataException($"The image media page at offset {compressedOffset:X} has an empty record group.");
        ReadImageSeparator(data, ref position, end, 5);
      }
      for (int i = 0; i < 6; ++i)
      {
        if (!TryReadImageMediaPageClosingRecord(data, position, end, out var closing))
          throw new InvalidDataException($"The media page closing record at offset {position:X} is missing or truncated.");
        _records.Add(closing);
        position = closing.NextOffset;
      }

      var image = new Image { Name = window.Name, DescriptionRecord = window, ImageBytes = png };
      ReadWindowDates(window, image);
      int split = text.Text.IndexOf("\r\n", StringComparison.Ordinal);
      image.LongName = split < 0 ? text.Text : text.Text[..split];
      image.Comment = split < 0 ? string.Empty : text.Text[(split + 2)..];
      Images.Add(image);
      return position;
    }

    // Both observed forms are plain TLVs; their declared payload length, not a parent boundary, determines NextOffset.
    static bool TryReadImageMediaPageClosingRecord(byte[] data, int position, int end, out TLVRecord record)
    {
      record = null!;
      if (position < 0 || position > end || end - position < 2 || data[position] != 0x80)
        return false;

      int length = data[position + 1];
      if (length > end - position - 2)
        return false;

      var payload = data.AsSpan(position + 2, length);
      bool matches = payload.SequenceEqual((ReadOnlySpan<byte>)[0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xb6]) ||
                     payload.SequenceEqual((ReadOnlySpan<byte>)[0x01, 0x11, 0x82, 0x01, 0x01, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xaf]);
      if (!matches)
        return false;

      record = CreateTLVRecord(data, position);
      return true;
    }

    ParentRecord ReadBoundedImageParent(byte[] data, int offset, int end)
    {
      int payload = offset + 1;
      if (offset >= end || data[offset] != 0x80 || !TryReadVariableInteger(data, ref payload, out uint length) ||
          payload > end || length < 4 || length - 1 > end - payload)
        throw new InvalidDataException($"The image page parent at offset {offset:X} has an invalid boundary.");
      return ReadParentTLVRecord(data, offset);
    }

    static void RequireImageBytes(byte[] data, int position, int end, ReadOnlySpan<byte> expected, string description)
    {
      if (position < 0 || position > end || expected.Length > end - position ||
          !data.AsSpan(position, expected.Length).SequenceEqual(expected))
        throw new InvalidDataException($"The {description} at offset {position:X} is missing or truncated.");
    }

    void ReadImageSeparator(byte[] data, ref int position, int end, int zeroCount)
    {
      if (position > end || end - position <= zeroCount)
        throw new InvalidDataException($"The image page separator at offset {position:X} is truncated.");
      for (int i = 0; i < zeroCount; ++i)
        if (data[position + i] != 0)
          throw new InvalidDataException($"The image page separator at offset {position:X} has nonzero padding.");
      if (data[position + zeroCount] != 0x0a)
        throw new InvalidDataException($"The image page separator at offset {position:X} is not closed by 0A.");
      _records.Add(new Separator000ARecord { Offset = position, Payload = data.AsMemory(position, zeroCount + 1) });
      position += zeroCount + 1;
    }

    static ReadOnlyMemory<byte> ReadImageMediaPng(byte[] decoded, int offset)
    {
      // The nested media lengths end at the same byte; the observed 24-byte media header ends at the PNG.
      const int outerLengthOffset = 0x84;
      const int innerLengthOffset = 0x90;
      const int pngOffset = 0xc8;
      if (decoded.Length < pngOffset + PngSignature.Length ||
          BinaryPrimitives.ReadUInt32LittleEndian(decoded.AsSpan(0x88, 4)) != 24 ||
          BinaryPrimitives.ReadUInt32LittleEndian(decoded.AsSpan(0xc0, 4)) != 24)
        throw new InvalidDataException($"The image media page at offset {offset:X} has an unsupported header.");
      uint outerLength = BinaryPrimitives.ReadUInt32LittleEndian(decoded.AsSpan(outerLengthOffset, 4));
      uint innerLength = BinaryPrimitives.ReadUInt32LittleEndian(decoded.AsSpan(innerLengthOffset, 4));
      if (outerLength > decoded.Length - 0x88 || innerLength > decoded.Length - 0xa0 ||
          0x88L + outerLength != 0xa0L + innerLength || 0xa0L + innerLength < pngOffset + PngSignature.Length ||
          !decoded.AsSpan(pngOffset, PngSignature.Length).SequenceEqual(PngSignature))
        throw new InvalidDataException($"The image media page at offset {offset:X} has invalid PNG boundaries.");
      int end = 0xa0 + (int)innerLength;
      int position = pngOffset + PngSignature.Length;
      bool first = true;
      while (position <= end - 12)
      {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(decoded.AsSpan(position, 4));
        if (length > end - position - 12)
          throw new InvalidDataException($"The PNG in the image media page at offset {offset:X} has a truncated chunk.");
        var type = decoded.AsSpan(position + 4, 4);
        if (first && (!type.SequenceEqual("IHDR"u8) || length != 13))
          throw new InvalidDataException($"The PNG in the image media page at offset {offset:X} has no IHDR chunk.");
        first = false;
        position += 12 + (int)length;
        if (type.SequenceEqual("IEND"u8))
        {
          if (length != 0 || position != end || !decoded.AsSpan(end - PngEnd.Length, PngEnd.Length).SequenceEqual(PngEnd))
            throw new InvalidDataException($"The PNG in the image media page at offset {offset:X} has an invalid IEND chunk.");
          return decoded.AsMemory(pngOffset, end - pngOffset);
        }
      }
      throw new InvalidDataException($"The PNG in the image media page at offset {offset:X} has no complete IEND chunk.");
    }
  }
}
