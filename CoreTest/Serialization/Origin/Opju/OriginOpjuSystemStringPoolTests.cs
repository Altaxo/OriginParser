using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuSystemStringPoolTests
  {
    private static readonly byte[] SystemPrefix = [0x01, 0x0B, (byte)'S', (byte)'Y', (byte)'S', (byte)'T', (byte)'E', (byte)'M', 0x03, 0x00, 0x8E, 0x02, 0x01, 0x00, 0x00, 0x00];

    [Fact]
    public void SystemPrefixedPoolDecodesWithoutChangingFramedBytes()
    {
      var body = FixturePool();
      var wrapped = SystemPrefix.Concat(body.Skip(1)).ToArray();
      var framed = Frame(wrapped);
      var original = framed.ToArray();
      var (next, pool) = ReadRun(framed);

      Assert.Equal(framed.Length, next);
      Assert.Equal(original, framed);
      Assert.Equal(body, pool.ToArray());
      var strings = DecodePool(pool);
      Assert.Equal(2, strings.Count);
      Assert.Equal("4,4", strings[1]);
      Assert.Equal("6,6", strings[5]);

      byte[] blockBytes = [0x0A, 4, 2, 1, 0, 1, 1, 0, 5, 0xCE, 0xFA];
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = blockBytes, Item = descriptor, ItemCount = 2 };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      Assert.Equal(new[] { "4,4", "6,6" }, decode(block, pool).Select(value => value.AsString()));
    }

    [Fact]
    public void UnrecognizedSystemPrefixDoesNotBecomeAStringPool()
    {
      var body = FixturePool();
      var wrapped = SystemPrefix.Concat(body.Skip(1)).ToArray();
      wrapped[10] ^= 1;
      var (_, pool) = ReadRun(Frame(wrapped));
      Assert.True(pool.IsEmpty);
    }

    [Fact]
    public void WrappedPoolStillValidatesItsLength()
    {
      var body = FixturePool();
      body[22]++;
      var (_, pool) = ReadRun(Frame(SystemPrefix.Concat(body.Skip(1)).ToArray()));
      Assert.Contains("invalid property length", Assert.Throws<InvalidDataException>(() => DecodePool(pool)).Message);
    }

    [Fact]
    public void CellReferencePropertyIsSkippedByLengthWithoutInterpretingItsBytes()
    {
      var pool = FixturePool();
      ReadOnlySpan<byte> introducer = "\x01\x2D_Storage_Cell_Ref_Data_\x05\x01"u8;
      byte[] properties = [.. introducer, 0x36, 0, .. pool[1..20], .. new byte[35], .. pool[1..]];
      var record = Frame(properties);
      var (next, body) = ReadRun(record);

      Assert.Equal(record.Length, next);
      Assert.Equal(pool, body.ToArray());
      Assert.Equal("4,4", DecodePool(body)[1]);

      // The declared size must stay within this property list.
      properties[introducer.Length] = 0x7F;
      Assert.Throws<InvalidDataException>(() => ReadRun(Frame(properties)));
    }

    [Fact]
    public void ColumnBPoolDecodesTheReportedRowsAndBlanks()
    {
      byte[] record = Convert.FromHexString(
          "7901235F4D5345525F535452494E47535F50534554050160009D000000F2177711111102000100040000000A0000008100000009000000415F3658335F756B" +
          "00415F38583409002431320A00001C00AB676B5F5730365F5230351100173310002B3135210000110014334C0009430009120060330000000000000A000000");
      var (next, pool) = ReadRun(record);
      Assert.Equal(record.Length, next);
      byte[] rows = Convert.FromHexString("0A043FFFFF3F0115010A13001D2E3E4F005F716800CEFA");
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = rows, Item = descriptor, ItemCount = 63 };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      var values = decode(block, pool);
      Assert.Equal(11, values.Count);
      Assert.True(values[3].IsEmpty);
      Assert.True(values[8].IsEmpty);
      Assert.Equal(new[] { "A_6X3_uk", "A_8X4_uk", "A_12X4_uk", "", "A_6X3_gk_W06_R05", "A_6X3_gk_W06_R3",
          "A_6X3_gk_W15_R05", "A_6X3_gk_W15_R3", "", "A_12X4_gk_W06_R05", "A_12X4_gk_W06_R3" },
          values.Select(value => value.IsEmpty ? string.Empty : value.AsString()));
    }

    private static byte[] FixturePool()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "TwoWorksheets.opju");
      var data = File.ReadAllBytes(path);
      var (record, _) = OriginOpjuParser.VariableLengthPrefixedRecord.Read(data, 0x2D2);
      return record.Payload.Slice(record.NumberOfLengthBytes, record.Payload.Length - record.NumberOfLengthBytes - 1).ToArray();
    }

    private static byte[] Frame(byte[] body)
    {
      Assert.InRange(body.Length, 1, 0x3FFF);
      byte[] length = body.Length < 128 ? [(byte)body.Length] : [(byte)((body.Length & 0x7F) | 0x80), (byte)(body.Length >> 7)];
      return [.. length, .. body, 0x0A, 0, 0, 0];
    }

    private static (int, ReadOnlyMemory<byte>) ReadRun(byte[] bytes)
    {
      var method = typeof(OriginOpjuParser).GetMethod("ReadRunBehindValueBlock", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var read = method.CreateDelegate<Func<byte[], int, (int, List<OriginOpjuParser.VariableLengthPrefixedRecord>, ReadOnlyMemory<byte>)>>(new OriginOpjuParser());
      var (next, _, pool) = read(bytes, 0);
      return (next, pool);
    }

    private static Dictionary<int, string> DecodePool(ReadOnlyMemory<byte> pool)
    {
      var decode = typeof(OriginOpjuParser).GetMethod("ReadStringPool", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<ReadOnlyMemory<byte>, int, Dictionary<int, string>>>();
      return decode(pool, 0);
    }
  }
}
