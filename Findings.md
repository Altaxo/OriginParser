# Findings

Running log of properties that have been figured out while implementing the Origin `.opju`
reader. Each entry describes the observed byte patterns, where they occur and how the parser
recognizes them.

---

## Worksheet dataset descriptor (dataset header)

**Where:** immediately after the record that carries the dataset (column) name, and immediately
before the 24 byte envelope record `9B 18` / `9D 18` that introduces the value block.

**Shape:** the descriptor is a `TLV` record whose payload is either two or four bytes:

```
8F 04 C8 10 03 03      9B 18 18 00 00 00 00 00 00 00 44 00 ...
^  ^  --  --  --  --   ^
|  |   |   |   |  +-- kind/flags of the value block (03 or 04)
|  |   |   |   +----- always 0x03 / 0x04
|  |   |   +--------- always 0x10 (high byte of the second 16 bit value)
|  |   +------------ 0xC8 / 0xCA / 0xE8 (low byte of the first 16 bit value)
|  +---------------- payload length 2 or 4
+------------------- tag: see below
```

**Important:** the tag names a *value class*, not a field role (see the exbound/opj spec, §2.5:
"A tag names a value's type/width class, not its field role"). Roles are positional. The tag used
for the descriptor therefore varies — `0x87`, `0x8d`, `0x8e`, `0x8f`, `0x90` and `0x93` were seen,
sometimes with different tags for different columns of one and the same workbook. Time columns use
`87 04 E8 10 03 04`, date columns use `93 04 E8 10 03 04`.

Corpus statistics (all `.opju` under `CoreTest/Serialization/Origin/TestFiles`, recursive):
309 envelope sites, every one of them preceded by a four byte descriptor. Two byte forms in use:
`8F 02 CA 10` (162), `8D 02 C8 10` (14), `8F 02 C8 10` (13), `8F 02 E8 10` (7), `90 02 E8 10` (4),
`8D 02 CA 10` (3).

**Parser:** `IsWorksheetDatasetDescriptor(TLVRecord)` recognizes the four byte form by its *shape*
(payload length 4, `payload[1] == 0x10`, `payload[3] in {0x03, 0x04}`, `payload[0] in
{0xC8, 0xCA, 0xE8}`) for the tags that were not accepted before, and keeps the tag restricted
rules for the previously known forms. `FindWorksheetDatasetCandidates` and
`HasWorksheetDatasetHeader` both call this helper.

> Note: changes to descriptor recognition must stay **purely additive**. Replacing the rules with a
> single tag-agnostic shape rule made 203 two byte records with tags `0x8d`/`0x8e`/`0x8f`/`0x90`
> drop out, which silently removed the sheet name and all column metadata of the text content tests.

---

## Column value type in the worksheet column designation region

**Where:** the designation region is separate from the dataset header. A column designation starts
with a header block of 10 or 13 bytes and is followed by the name record and a descriptor record.

Two header layouts occur:

```
empty column:      80 2D 07 10 01 00 00 01 00 | 88 01 41 | 88 02 02 0A | 82 02 01 60 | 8F 01 60 | 8D 01 B1 | BF BF BF BF BF BF
populated column:  ... 0A 80 2F 01 10 80 03 01 00 09 | 81 01 01 | 83 01 41 | 88 02 02 0A | 82 02 01 60 | 8F 01 20 | 8D 01 B1 | BF x6
				   \-------- 13 byte header --------/   row marker  name      descriptor
```

* If the name record has tag `0x88` (length 1) the header is the 10 byte *long* form.
* If the name record has tag `0x82` or `0x83` (populated column) the header is the 13 byte *short*
  form, introduced by a `81 01 <row>` marker record directly in front of the name record.

**Descriptor `88 02 XX YY`:** the first byte is the value type code, the second byte is the format
byte of the value type specification:

| code | value type |
| ---- | ---------- |
| 1 | Text |
| 2 | Time |
| 3 | Date |
| 4 | Month |
| 5 | Day |
| 9 | TextNumeric |

The one byte form `88 01 XX` carries the same code without the format byte, which then counts as the
default `00`. Both forms are mapped by the same switch in `ApplyWorksheetColumnDesignations`. The nine
byte `88` form includes binary (`0x0E`) and color (`0x0F`) types, plus the observed extended Date and
TextNumeric descriptors described below; other nine-byte shapes remain unsupported.

> Note: for a populated column the scan accepts a descriptor of one or two bytes whose code is `01`
> to `05` or `09`. The one byte form is observed there for `01`, `09`, `02`
> (`ValueTypeSpecificationForTime\OneBookOneSheetOneTimeColumn_HH_MM`) and `03`
> (`ValueTypeSpecificationForDate\OneBookOneSheetOneDateColumn_DDMMYYYY`); for `04` and `05` it is only
> observed for empty columns, so accepting it there is inferred from the other codes.

> Note: `ApplyWorksheetColumnDesignations` bails out (`return`) unless the number of accepted
> candidates equals the number of datasets and each candidate has the expected ordinal and name. A
> single rejected candidate therefore removes name, long name, unit, comment, width **and** value
> type of *all* columns.

---

## Column value type specification

**Where:** the same designation descriptor record as the value type code. For Text, Time, Date, Month
and Day the value type code is the high byte of the 16 bit value type specification and the second
payload byte is its low byte, so the specification is `(payload[0] << 8) | payload[1]`. A one byte
descriptor omits the format byte, which then counts as `00` and is the default specification of that
value type — `88 01 02` is `0x0200` (`Time_HH_MM`), `88 01 01` is `0x0100` (`Text_Default`).

The `ValueTypeSpecificationForTime` fixtures vary only that one byte and cover the whole observed
time range:

| payload | specification | displayed as |
| ------- | ------------- | ------------ |
| `02` (`02 00`) | `0x0200` | `HH:mm` |
| `02 01` | `0x0201` | `HH` |
| `02 02` | `0x0202` | `HH:mm:ss` |
| `02 03` | `0x0203` | `HH:mm:ss,##` |
| `02 04` | `0x0204` | `hh pm` |
| `02 05` | `0x0205` | `hh:mm pm` |
| `02 06` | `0x0206` | `mm:ss` |
| `02 07` | `0x0207` | `mm:ss,##` |
| `02 08` | `0x0208` | `HHmm` |
| `02 09` | `0x0209` | `HHmmss` |
| `02 0A` | `0x020A` | `HH:mm:ss,###` |
| `02 0B` | `0x020B` | `DDD` |
| `02 0C` | `0x020C` | `DDD:HH` |
| `02 0D` | `0x020D` | `DDD:HH:mm` |
| `02 0E` | `0x020E` | `DDD:HH:mm:ss` |
| `02 0F` | `0x020F` | `DDD:HH:mm:ss,##` |
| `02 10` | `0x0210` | `DDD:HH:mm:ss,######` |
| `02 11` | `0x0211` | user defined (`Custom1`) |

Date columns use the same scheme with the code `03`. The `ValueTypeSpecificationForDate` fixtures vary
the low byte over `01`, `06` to `0F` (their names are `_LongDate`, `_Day_LETTER`, `_YYYY`, `_YY`,
`_DDMMYYYY_HH_MM`, `_DDMMYYYY_HH_MM_SS`, `_YYMMDD` and the `_YYMMDD` time variants) and over the
default, which `_DDMMYYYY` serializes as the one byte `88 01 03`. Counting the two byte form over all
`.dump` files under `CoreTest/Serialization/Origin/TestFiles` gives 40 sites, 23 with the time code and
17 with the date code; `02 00` only occurs in the one byte form.

Numeric, TextNumeric, Binary and Color designations use the `8D`, `8F`, `8A` and `8B` descriptors or
the `88` form. Numeric columns can also use one- or two-byte `88` payloads whose first byte is a
numeric format code: `10` (Scientific), `20` (Engineering), `30` (DecimalWithMarks), `40`
(Scientific) or `50` (UserDefined). The `WksDifferentNumericFormattings` fixture verifies these
mappings; unrecognized codes still throw.

Two constrained extended descriptors occur in the worksheet designations. The populated TextNumeric
form is nine bytes, starts `09 00`, and has the observed parameter shape
`09 00 {03|13} 00 00 {03|0B|14} 00 30 61`; the extended Date form is exactly
`03 09 03 00 00 1D 00 10 60` and represents Date with specification `0x0309`. These are explicit
recognized forms, not a general acceptance of arbitrary nine-byte descriptors.

For Numeric, TextNumeric, Binary and Color columns without one of these recognized forms, the
specification remains unresolved and keeps its default `Numeric_Decimal`.

**Parser:** `ApplyWorksheetColumnDesignations` derives the specification in the same place as the
value type and assigns every explicitly recognized specification to `AbstractColumn.ValueTypeSpecification`;
columns with an unresolved specification retain the default. The `ValueTypeSpecification` enum gained
the members `0x020B` to `0x0211` observed in the time fixtures.

---

## User defined format string in the column long name field

**Where:** the combined long name, unit and comment field of a worksheet column starts with the tag
byte `0x9A`. Behind the tag either the text follows directly or a metadata block does:

```
9A 00                           <outer> <inner> <UTF-8 text + NUL> 0A 00
9A <L> <L bytes of metadata> 0A <outer> <inner> <UTF-8 text + NUL> 0A 00
```

`L` is the length of the metadata block. For the built in formats that block is the single byte `00`,
which gives the previously known prefix `9A 01 00 0A`; the two byte form `9A 00` was only ever seen
with the three bytes `84 01 08` directly in front of the field. A longer block appears in
`ValueTypeSpecificationForTime\OneBookOneSheetOneTimeColumn_Custom1.opju`, whose column uses the user
defined time specification `0x0211` and whose block is 34 bytes:

```
9A 22 01 0B "SYSTEM" 03 00 58 01 98 02 03 0E "hh:mm:ss;### T" 00 00 00 00 0A 17 16 "TimeColumn..."
   \------------------------- metadata block ------------------/  ^ text as before
```

The user defined format string therefore lives in this metadata block and not in the designation
descriptor, which only carries `02 11`. The framing of the sub records inside the block is not decoded
yet, so the parser recovers the long name, unit and comment but not the format string.

**Parser:** `ApplyWorksheetColumnLongnames` determines the prefix length while scanning for the tag
byte and passes it to `TryReadWorksheetColumnLongname`, which reads the text behind the block. As
before, the field is applied only when one well formed field was recovered per dataset.

---

## Column width: short layout format code `0x20`

**Where:** after the designation records. Display widths are stored little-endian in tenths of a
column unit in a `0x8d` record. Three layouts occur:

1. **short:** `8F 01 <fmt>` + `8D 01|02 <width>` + six `BF` filler bytes
2. **standard:** `89 01 01` + `82 xx` + `8D 01|02 <width>`
3. **combined:** seen in empty numeric columns, where the scanner merges the count with the
   preceding descriptor (see the `combinedLayout` condition).

The format byte of the short layout is `0x60` in most workbooks but `0x20` in others (corpus:
`8F 01 20 8D 1` at 99 sites, `8F 01 60 8D 1` at 26 sites). Some workbooks contain *both* patterns,
where the `0x20` occurrences belong to the long/standard layout instead — accepting `0x20`
unconditionally double-counts those columns, `widths.Count != columns.Count` and no width is applied
at all.

**Parser:** `ApplyWorksheetColumnWidths` collects two lists in one pass — a strict list (`0x60`
only, exactly the previous behaviour, consuming the record pair) and a relaxed list that additionally
accepts `0x20` without consuming the pair. The strict list is used when its length matches the
number of columns, otherwise the relaxed list is used if it matches; if neither matches, no widths
are applied.

---

## Time column values

Time values are stored as day fractions, like all numeric column values, in the block introduced by
the `9B 18` / `9D 18` envelope. The envelope payload holds the block length as a little-endian 64 bit
value at payload offset 8; the block itself starts with `0A 05`, followed by a varint row count and a
varint run control.

The run control encodes the number of values (`control / 2` for an even control,
`control / 2 + 1` for an odd one). An odd control introduces a delta (FCM) run marked by `0x0C`,
decoded by `TryDecodeDoubleRows`. `0x65` as a run control means "the rest is empty / NaN".

Displayed time format `HH:MM:SS.mmm` is *not* limited to one day: `99:00:00.123` is 99 hours, i.e.
`(99 * 3600 + 0.123) / 86400 = 4.125001423611111` as a day fraction. `23:59:59.999` is
`(86400 - 0.001) / 86400`, `25:00:00.000` is `1 + 1/24`.

## Date column values and precision

The `DateContent` fixtures use the same lossless double encoding as numeric and time columns.
Their date scale is `2440587 + (date - new DateTime(1970, 1, 1)).TotalDays`, with integer values
at midnight (half a day below conventional astronomical Julian dates).

In `OneBookOneSheetOneDateColumn_Row0.opju`, the first FCM prediction is zero and the eight
literal bytes `CE A0 C8 7B 58 C7 42 41` directly represent the IEEE 754 double
`2461360.967060185`, matching the documented `16.11.2026 23:12:34`. The test expectation
`2461360.96706019` is rounded, differing by about 0.443 milliseconds.

Similarly, `OneBookOneSheetOneDateColumn_Row0To8.opju` starts with literal bytes
`46 0D 7F 53 F1 9F 42 41`, representing `2441186.6523148147` for
`23.08.1971 15:39:20`. The test expectation `2441186.6523148` differs by about
1.287 milliseconds. These differences are already present in the expected decimal literals,
not introduced by decompression. For precise regression checks, derive expected values from
the documented calendar dates rather than copying rounded decimal day counts.

---

## Parent records (unnamed records that contain child records)

**Where:** one in front of every worksheet dataset and one in front of every column format description.
In `SysVariations/ColumnComment/OneBookOneSheetFiveColumns_A_B_C_D_E.opju` the description of the first
column dataset starts at `0xE5` with `80 33`, i.e. tag `0x80` and length byte `0x33` (51), and the five
column descriptions of that file start at `0xE5`, `0x15A`, `0x1DB`, `0x24F` and `0x2D1`; the five column
format descriptions start at `0xAAC`, `0xB0E`, `0xB6D`, `0xBCE` and `0xC31`.

**Shape:** `<tag> <length> <sub-header> <child records>`. The first byte of the content is the byte count of
the sub-header, so `03 00 00 01` is the three byte sub-header `00 00 01`, `01 10` is the one byte sub-header
`10`, and the record at `0x58C` starts with `0A 00 00 23 C9 02 3D 00 2D 03 A1`, i.e. a ten byte sub-header.
Behind the sub-header the child records follow directly; byte runs between two children, which carry e.g. the
doubles of a column description, are kept as gaps.

```
80 33 | 03 00 00 01 | 80 01 FA | 80 03 A0 0F 01 | ... | 8F 04 C8 10 48 03 | 9B 18 ...
^  ^    ^     ^      ----------------------------------^                  ^
|  |    |     +-- sub-header bytes                   content end 0x119     the record
|  |    +-------- sub-header byte count (three)                            behind the
|  +------------- length byte, one byte more than the content              parent
+---------------- tag 0x80..0x9F
```

**Important — the length byte counts one byte too many:** the content of an unnamed parent record ends at
`offset + 1 + length`, not at `offset + 2 + length` as it does for a plain candidate record. For `80 33` at
`0xE5` the content is 50 bytes wide and ends at `0x119`, and the byte at `0x119` is already the tag of the
value block envelope `9B 18`. The named form, the window description, is the exception: its length byte
counts its content exactly, so `80 77` at `0x362` ends at `0x3DB`.

**Decisive evidence:** a byte pair in the `0x80`..`0x9F` range with a plausible length is only a candidate,
so the child run decides. A record is accepted as a parent when the run closes the content exactly: the first
child starts immediately behind the sub-header, every child stays inside the content, and the last child ends
exactly at the content end. A candidate whose content would end in the middle of a byte run is rejected and
stays an unknown region.

**Corpus:** the rule holds for every file of the fixture corpus. The parser recognizes 1404 parent records in
the 212 fixture files, all of them with tag `0x80`, every one closed by a child record, and the record list of
every file stays an exact partition of the body. The counts behave as expected: a file of the `NumberOfColumns`
folder with *n* columns holds *2n + 2* parents, i.e. two parents per column, and the file above holds twelve of
them for its five columns. Two of those twelve, at `0x58C` and `0x974`, were not listed in the hand written
notes but fit the same framing; their sub-headers start with `0A 00 00 23 …` and `03 00 00 06` instead of the
`03 00 00 01` of a dataset description or the `01 10` of a format description. Graph object descriptions use the sub-header `01 11`, e.g. the twelve
records from `0xA56` of `SysVariations/NumberOfWindows/OneGraph.opju`; before parent records were recognized
those were read as a single plain `TLV` record whose payload held the whole graph object. A few
parent-shaped candidates are still rejected because their content does not close with a child record, e.g.
`80 2C 03 00 00 23 …` at `0x87D` and `80 39 0A 00 00 23 …` at `0x8D4` of
`SysVariations/ColumnWidth/OneBookOneSheetTwoColumns.opju`; their content is not yet understood.

**Length limit:** no parent of the corpus declares more than `0x7F` bytes, and the two candidates that do are
false positives. The record `81 80 01 30 …` at `0x7CB` of `SysVariations/NumberOfWindows/OneGraph.opju` carries
a tag that no parent carries anywhere else, and the long child record that keeps its child run together starts
inside float data: the bytes `00 00 80 3F`, the float 1.0, read as the record `80 3F` with 63 payload bytes.
That is why `MaxParentLength` stays at `0x7F`.

**Parser:** `TryReadParentRecord` accepts a tag `0x80`..`0x9F` with a length of `4`..`0x7F` whose payload is
`<sub-header length> <sub-header>` followed by a child run that closes the content. The named form is left to
`TryReadWindowRecord` (see the next section), because a window description counts its content exactly.
`ScanRecordStream` tries the parent rule *before* the plain candidate rule, and the start of a parent is also
a resynchronization point for gap loops, so a parent is never swallowed by a plain record that merely starts
inside its content. `ParentRecord` derives from `TLVRecord`: its payload is the whole content, i.e. the
sub-header followed by the bytes of the child records, and its `NextOffset` is `ContentEnd` rather than the end
of a plain record with the same length byte. The children are held by the parent in `Children` and are *not*
entries of the top level `Records` list, which therefore stays an exact partition of the body.

**Two views:** the interpretation passes locate a dataset by walking the records that follow one another, so
they need the children in byte order at the place of their parent. `FlattenRecords` derives that linear view
from the record tree: a parent contributes a `ParentHeaderRecord` — the tag, the length byte and the sub-header,
ending where the first child begins — followed by its children. The header is deliberately not a `TLVRecord`, so
a pass cannot mistake it for an ordinary value, and `TryCopyRecordBytes` re-adds its tag, length byte and
sub-header bytes from it. The flat view is derived and is never used to decide a boundary.

---

## Window description records (records that contain child records)

**Where:** one record per top-level window. In `SysVariations/NumberOfWindows/OneEmptyWorksheet.opju`
the worksheet window `Biro` starts at `0xEC` with `80 76`, i.e. tag `0x80` and length `0x76` (118).

A window description is the *named* form of the parent record of the previous section: its content starts with
a name field instead of a sub-header length byte, and its length byte counts the content exactly, so the record
ends at `offset + 2 + length` and not at `offset + 1 + length`.

**Shape:** the payload is a name field, a run of child `TLV` records and a short trailing area:

```
80 76 | 06 00 00 42 69 72 6F | 92 0C ... 81 08 ... | C1 FF 05 3C 03 00 00 11 80 01 FC ...
^  ^    ^  --  --  --- name ---  -- 8 child records --  ^ trailing area, starts with a
|  |    |  |     |                                        non-TLV byte
|  |    |  |     +-- the name bytes (4 = field length - 2)
|  |    |  +-------- two zero bytes
|  |    +---------- field length, counting its own two zero bytes
|  +--------------- payload length 0x76, above the limit of the plain candidate scan
+------------------ tag 0x80..0x9F
```

The child run ends at the first byte that is not a candidate tag. Every window of the
`NumberOfWindows` fixture folder — worksheet, matrix and graph alike — has eight child records and a
declared length of `114 + length of the window name` (`80 76` for `Biro`, `80 77` for `Quark`, `80 78`
for `Annika`), so the length byte is always above `0x60`.

**Important:** the plain candidate scan rejects lengths above `MaxTLVLength` (`0x60`), so these
records used to be swallowed into an unknown region and the window name was invisible. Because only
lengths that the plain scan rejects can be window descriptions, recognizing them cannot change any
record that was parsed before.

**Parser:** `TryReadWindowRecord` accepts a tag `0x80`..`0x9F` with length `0x61`..`0x7F` whose
payload is `<field length> 00 00 <printable ASCII name>`, followed by at least four child records and
1..32 trailing bytes. `ParseIntoRecords` calls it when the plain `TLV` attempt fails, and the start of
a window record is a resynchronization point for gap loops. The parent rule of the previous section is tried
before it, but cannot take a window description away, because that rule rejects a payload that starts with a
name field. The child records are *nested*: they are available through `WindowRecord.Children`, not as
top-level entries of `Records`, so passes that scan `Records` cannot see them.

**Window types:** a window candidate is a matrix when its name matches exactly one matrix dataset
candidate, a graph when its description holds the application marker in the graph form (see the graph
section below), and a worksheet in every other case. A notes window is not a window candidate at all,
because its description carries no name field (see the notes section below). `ApplyMatrixAndGraphWindows`
and `ApplyNoteWindows` model the windows that are not worksheets, and `ApplyWindowFolders` gives all of
them the folder path of their project tree entry.

---

## Long name and comment of a window

**Where:** the marker `80 01 FC C0 FF 02 00 39 8C 01 48 8B 04 FF 7F 00 00` sits in the trailing area
of the window description, *inside* the declared length (`0x154` for `Biro`). The length byte that
follows the marker is the first byte *behind* the record (`2D` at `0x164`), so the text block
straddles the record boundary.

**Shape:** `<length> <long name>\r\n<comment>` terminated by `00 0A`. For `Biro`, `2D` = 45 bytes
hold `Ächt\r\nThis is the first window, a worksheet\0`. A window without a comment has no line break.

**Parser:** `ApplyWorksheetBookMetadata` searches the area of a window (up to the next window
candidate or the next indexed preview image) for that marker. A book receives the metadata only when
its name occurs exactly once among the books and once among the windows, and when the area contains
exactly one decodable long name.

**General form:** the long marker above ends with the six bytes `8B 04 FF 7F 00 00`, and those six bytes
are the *end of the window description itself* — the trailing block always closes with a record
`<0x8B|0x9B> 04 FF 7F 00 00`. Of the 253 window descriptions of the corpus, 224 end that way (221 with
tag `0x8B`, 3 with tag `0x9B`), and 220 of them are followed by a decodable long name block. The 33
descriptions that match neither rule belong to windows without a long name (e.g. `Book1` of
`OneWorksheet.opju`, `MBook1` of `Matrix137x179.opju`). The long name of a matrix or graph window is
therefore read from the block directly behind its description, behind the closing record of the trailing
block; the marker in front of it is not the same for every window type (`8C 01 48 8B 04 FF 7F 00 00` for
a worksheet, `9B 04 FF 7F 00 00` for the matrix `Aachen`, `8B 01 60 8B 04 FF 7F 00 00` for the graph
`Valencia`), which is why only the six closing bytes and the block behind the record are matched there.

---

## Sheet name marker of a sheet without columns

**Where:** in the sheet description of a worksheet. A sheet *with* columns announces its column count
in `89 01 <columns>` followed by `80 01 F7`; a sheet *without* columns merges both records into the
single record `8D 01 F7`. Both markers are directly followed by the sheet name block.

**Shape of the name block:** `C0 FF` plus an `8E` record plus a record holding the name, closed by
`0A 00 10 01` for worksheet sheets. Two framings occur (of 227 raw marker sites in the corpus, 225 use the usual framing,
one uses the short framing, and one is a coincidental byte sequence inside a graph window):

```
usual:  C0 FF 8E 04 FF 01 00 04 A4 <len> <name> 0A 00 10 01     (226 sites)
short:  C0 FF 8E 02 FF 01          A6 <len> <name> 0A 00 10 01  (Quark in
                                                       OneEmptyWorksheet_OneMatrixOneWorksheet.opju)
```

Matrix sheet name records use the same `A6 <length> <name>` record, but close with `0A 00` and are
followed immediately by matrix metadata (for example `40 01 0B "SYSTEM"`). The shorter trailer is observed in
`Matrix137x179.opju`, `Matrix71x29.opju` and `Matrix2x3OfDifferentTypes.opju`.

The sheet description carries its column count in the `89 01 <count>` record; the matrix dataset's item count divided
by that column count gives the row count. For `Matrix137x179.opju`, the count is 137 and the dataset has 24,523 items,
so the sheet has 179 rows; in this fixture the decoded values are already in row-major order.

Matrix coordinates are stored in the remaining matrix-window area as named properties: `91 02 X1`, `91 02 X2`,
`91 02 Y1` and `91 02 Y2`, each followed by `A6 01 28 94 01 FF 92 00 80` and a length-prefixed value. For example,
`X1=13` is encoded as `80 04 02 31 33 8F`, where `02` is the text length and `31 33` is ASCII `13`. The neighboring
`Matrix71x29.opju` fixture also uses compact encodings for repeated nines: `C0 39 8E` represents `999` and
`C1 39 8D` represents `9999`.

**Parser:** `ReadSheetDescription` selects the two-byte matrix trailer only for matrix windows, while worksheet sheet
records retain `0A 00 10 01`. It collects the declared matrix column count; `ApplyMatrixSheetName` uses the matching
dataset item count to set row count and copies its row-major values. `ApplyMatrixCoordinates` reads the four named
coordinate properties only within the matrix window's bounded area and leaves defaults unchanged when a property is
absent. Worksheet books continue to be derived from dataset names (`Book1_A`) of their columns.

---

## Project tree: folder entries and their file entries

**Where:** the project explorer tree block starts after the last indexed preview image, introduced by
the marker `80 06 04 DE 36 10 03 89` with a preceding little-endian `uint32` native length. It is the
only place that stores the folder of a window.

In a project that holds no preview image at all, the block is searched for from the `PrvwOPJU` marker
record on, because there is no last image to start behind. In `NumberOfWindows\OneNote.opju` the marker
record ends at `0x53` and the tree block starts at `0x21F` with the native length 279, in
`TwoNotes.opju` it starts at `0x31F` with the native length 427; both files hold only notes windows.

**Shape of a folder entry:** `80 <header length>` `TLV` whose payload begins with a variable type
prefix (`01 04 8C 10`, `03 00 00 01 8A 10` or `8D 10`) followed by the parent GUID and the folder's
own GUID; then `00`, `uint32` name length, `0A`, the NUL-terminated name, the folder marker
`0A 04 07 01 47 C0 11 01 01 9C 0A`, a `<properties length>` block that must be followed by `0A`, and
the entries marker `04 A1 01 64 80 0A 02 75 62 0A`.

**File entries:** the byte behind the entries marker is `fileCount / 2`, then `fileCount` entries,
then `folderCount / 2` and the sub folders. Every entry has the same framing — a zero byte, one value
record, a terminating zero byte — while the value differs:

| Value record | Meaning |
|---|---|
| `80 01 85` | The window with ordinal 0 (short form). |
| `80 04 81 01 <ordinal> 80` | The window with the given ordinal. |
| `80 05 03 00 00 10 82` | A *notes* window. Behind the first byte is the 24 bit little-endian value `00 00 10`, i.e. the file type `0x100000` that the legacy `.opj` project tree uses for notes windows; the leading byte (here `03`) is an object id whose meaning is not established. |
| `80 07 05 00 00 10 00 01 80` | A notes window of the same form with two additional bytes (here the id is `05`). |

The ordinals refer to the window candidates of `FindWindowCandidates` in file order, and — because a
notes window lies between them in the file — to the notes windows as well. Corpus statistics over the
212 files whose tree parses: 210 entries of the short form, 15 entries with an explicit ordinal
(`81 01 01 80` 9x, `81 01 02 80` 5x, `81 01 03 80` 1x) and 5 notes entries; no other form occurs.

A notes entry contributes no ordinal of its own. The ordinal is recovered by elimination: the ordinals
that no other file entry uses are exactly the positions the notes windows have in the file order of all
windows, and the tree is only accepted when both sets are equal (see the notes section below).

**Notes entries and notes windows correspond one to one:** the corpus holds 5 notes entries in 4 files
and exactly 5 notes windows, and the files are the same. `NumberOfWindows\OneEmptyWorksheet_OneMatrix.opju`
shows what happens to the tree entry when a notes window is deleted: the `_README.txt` of that fixture
reports the deleted notes window `Lenja`, and neither the window nor a notes entry is left - the tree of
that file holds only the two entries `81 01 01 80` in `Mömmern\Döra` and `85` in `München`, and no byte of
the name `Lenja`, the long name `Kassel` or the note text occurs anywhere in the file, neither in UTF-8
nor in UTF-16. A notes entry can therefore be read as evidence that a notes window exists.

**The folder structure itself is stored here, and only here:** every folder entry except the invisible
root entry names a folder, and the path of a folder is the path of its parent joined with the entry name
by a backslash. The root entry carries the project name (`TwoFoldersTwoSubfoldersOneSubfolder` with the
name length `0x24` including the NUL in the fixture of the same name) and is not part of any path. The
names are UTF-8, NUL-terminated (`4D C3 BC 6E 63 68 65 6E` is `München`). A folder is written even when
it holds nothing: the root of that fixture has `fileCount = 0` (the byte `00` at `0x1B0`) and
`folderCount = 2` (the byte `04` at `0x1B1`), so a folder without any window survives only in the tree.

The `SysVariations\NumberOfFolders` fixtures vary nothing but the folder structure, and their folder
counts are 0, 1, 2, 3 and 5: `NoFolder.opju` holds no folder entry at all, `OneFolder.opju` only
`Überlingen`, `TwoFolders.opju` `München` and `Überlingen`, `TwoFoldersOneSubfolder.opju` adds the
sub folder `München\Äsund`, and `TwoFoldersTwoSubfoldersOneSubfolder.opju` holds `München`,
`München\Äsund`, `München\Äsund\Öhren`, `Überlingen` and `Überlingen\Ößburg`. The tree block of the last
file starts at `0x12D` with the native length 515, so it ends at `0x32C`; the root entry starts at
`0x135` and the last folder entry ends at `0x32A`, leaving the two zero bytes the acceptance test
tolerates. None of these files holds a window, which shows that the tree block and its folder entries are
written independently of the windows they would list.

**Parser:** `TryReadFolder` parses the generic entry framing, so an entry of an unknown form is skipped
rather than rejecting the whole tree; only the entries of a known form contribute an ordinal or a notes
path, and every folder entry contributes its path. `TryReadProjectTree` locates the block and accepts it
only when it parses without leftovers and lists every window exactly once - a notes entry counts as a
listed window only when a notes window was
actually recognized, and the tree is rejected as a whole when the free ordinals are not exactly the
positions of the notes windows. As a safety net for a notes window that escapes recognition, the block is
then read a second time with the notes entries ignored, which keeps the folders of the other windows
readable; no file of the corpus needs that second pass. `ApplyWindowFolders` applies a path to the book,
matrix or graph whose name is unique among the window candidates and among the modeled windows, and it
reports every folder path of the accepted tree in `Folders` - a project that holds no window at all
therefore still yields its folder structure.

---

## Notes windows use a different description

**Where:** a notes window description does not carry its name in a name field. In
`NumberOfWindows\OneNote.opju` the description of `Lenja` starts at `0xFB` with `80 3F` (length 63) and
its payload begins `01 1A 80 01 1A` instead of `<field length> 00 00 <name>`, so `TryReadWindowRecord`
does not recognize it and the description stays inside an unknown region. The name is carried by the
record `93 06 "Lenja\0"` at `0x13B`, whose tag byte is the last byte inside the declared length of the
description — the declared length is one byte too long, comparable to the known `PrvwOPJU` short-length
special case.

**Shape:** behind the name record follows `0A <length> <text> 00 0A`, where the length counts the text
bytes and the terminating NUL. The text holds the long name, the comment and the content of the note:
`Kassel\r\nThis is the note window L_e_n_j_a\nThis is content inside the notes window:\r\nHere a second
line.`. Long name and comment are separated by `\r\n` as in every other window type; the content starts
behind a line feed that is *not* preceded by a carriage return. The name record tag is `0x93` in three
fixtures and `0x96` in `OneEmptyWorksheet_OneMatrixOneWorksheetOneNote.opju`.

**Recognition:** the sequence `<93|96> <len> <printable name> 00 0A <len> <text> 00 0A` was searched for
throughout the corpus: it matches exactly the five notes windows that exist there and nothing else. The
description itself is not used for recognition, because its child run is not stable — the record holding
the modification date is a plain `TLV` in some fixtures (`80 10 <creation> <modification>`, `80 11 ...`)
and starts with the non-tag bytes `C0 55` in others, which cuts the child run short and would make a
child-count rule unusable.

**Window ordinal:** the project tree lists the notes window without an ordinal (see the section above).
The ordinal is recovered by elimination: the ordinals that no other file entry uses must be exactly the
positions the notes windows have in the file order of all windows, and the tree is accepted only when
both sets are equal. In `OneEmptyWorksheet_OneMatrixOneWorksheetOneNote.opju` the explicit entries use
0, 1 and 2 for `Aachen`, `Mira` and `Biro`, leaving 3 for `Lenja`, which is the fourth window in the file.
The notes entries of the tree are paired with the notes windows in the order the tree lists them and the
file holds them; in `TwoNotes.opju` that is `Lenja` before `Lissabon`, which is the file order.

**A notes window leaves its tree entry behind when it is deleted:** the tree of
`OneEmptyWorksheet_OneMatrix.opju` holds no notes entry at all, although the fixture was made by deleting
the notes window `Lenja` (see the project tree section above). The 5 notes entries of the corpus therefore
belong to the 5 notes windows one to one, which is what makes the elimination rule and the pairing by
order reliable.

**Parser:** `FindNoteWindowCandidates` collects the notes windows by the signature above and decodes
name, long name, comment and content; `ApplyNoteWindows` builds a `Note` for every one of them, and
`ApplyWindowFolders` gives them the folder path of their tree entry. Notes windows are not added to
`FindWindowCandidates`, because the passes that use the record index of a window candidate (sheet names,
column widths, book metadata) cannot work with a description that is not a parsed record.

---

## Graph windows

**Where:** the child records of the window description. Every window description of the corpus (253 of
them) holds a child that carries the ASCII text `ORIGIN`, the name of the application that wrote the
project.

**Shape:** for a worksheet or a matrix that child is
`83 0D 05 00 04 00 02 11 11 4F 52 49 47 49 4E` — tag `0x83`, length `0x0D`, the text behind a seven byte
prefix. For a graph it is `81 06 4F 52 49 47 49 4E` — tag `0x81`, length 6, the text alone. 251 of the
253 descriptions use the first form; the two that use the second are the graph windows `Valencia` in
`NumberOfWindows\OneGraph.opju` and `NumberOfWindows\OneEmptyWorksheet_OneGraph.opju`. A graph
description differs in two further children: its third child is `82 04 20 19 3B 13` where a worksheet or
matrix has `81 01 20`, and the record that holds the two dates is `85 11 <creation> <modification>`
where the others have `86 10 <creation> <modification>`.

**Parser:** `IsGraphWindowRecord` requires the `ORIGIN` child to have tag `0x81` and payload exactly
`ORIGIN`, and rejects the description when any child of tag `0x83` ends with `ORIGIN`. The first child
tag of a description cannot be used for this: it ranges over `0x89`..`0x95` for worksheets and matrices
and is `0x8E` for the graph, but `0x8E` also occurs for the matrix `MComplex`.

---

## Matrix windows and the name of a matrix sheet

**Where:** a matrix window is announced by its matrix dataset — the name record that is followed by the
matrix type marker `90 02 CA 50` or `CA 51` (see `FindMatrixDatasetCandidates`). The tag of that name
record is `0x95`, `0x96` or `0x97`; `0x96` was not accepted before and occurs twice in the corpus, both
times for the matrix `Aachen` of the `NumberOfWindows` fixtures.

**Shape of a matrix sheet description:** the sheet of the three `NumberOfWindows` matrices ends with

```
81 01 06 | 90 08 <8 bytes> | 89 01 25 | 80 01 F7 | C0 FF 8E 04 FF 01 00 04 A4 09 <name> 0A 00 10 01
```

which is the sheet-with-columns signature of a worksheet (`TryReadWorksheetSheetName`) with the ordinal
marker `84 01 07` replaced by `81 01 06` and the `88 08 <8 bytes>` record replaced by
`90 08 <8 bytes>`. The name block framing is identical. The signature occurs three times in the corpus,
in the three matrix fixtures of `NumberOfWindows`, and always names the sheet `Maßricht`; the value `25`
behind `89 01` is not interpreted. The matrix sheets of the other matrix fixtures (`MBook1`, `MReal`,
...) are not described this way — their names are only visible through the `94 FF FF 01 00` sheet-name
signature — so a matrix window without such a sheet description keeps an empty sheet list.

**Parser:** `TryReadMatrixSheetName` reads the signature above from the records of the window area of a
matrix window; `ApplyMatrixAndGraphWindows` creates a `Matrix` for a window whose name matches exactly one
matrix dataset candidate, and gives it the sheets found in its window area. A matrix window is not turned
into a `Book`, because it has no columns: `AddWindowOnlyBooks` only accepts the sheet-without-columns
signature of a worksheet, which a matrix sheet description does not match.

---

## The preview image table pointer can be null

**Where:** the payload of the `PrvwOPJU` record, behind the eight marker bytes.

**Shape:** the marker record is `81 0A` followed by `PrvwOPJU` and an 8-byte little-endian offset of the
preview image table, so its declared length `0x0A` is six bytes short of the 16-byte payload. In `OneNote.opju`,
`TwoNotes.opju` and the five variations of `SysVariations\NumberOfFolders` those eight bytes are all zero: the project
contains no preview image at all, therefore it has neither an image table nor a single `89 50 4E 47` PNG signature
anywhere. Those files hold only notes or folder windows, which matches the observation that every fixture with a
preview image contains at least one worksheet, matrix or graph window.

**Parser:** `OriginOpjuParser.RegisterEmbeddedImages` and `OriginOpjuRecordParser.ReadImageTable` both skip the image
table when the pointer is zero. A zero pointer is a missing image table, not a truncated one, so it must not be reported
as an invalid table; scanning simply continues behind the marker record.

---

## End of a text column value block

**Where:** behind the last string of the value block of a text column.

**Shape:** the block ends with `02 01 00 0A`, or with a longer run of zero bytes closed by `0A 00`
directly in front of the window description of the sheet. That window description is a record of its
own, so its bytes must not be read as part of the value block.

**Parser:** `TryDecodeTextDataset` verifies the seven bytes `00 00 00 00 00 0A 00` plus a following
candidate tag (`0x80`..`0x9F`) against the raw project bytes instead of reading them through the
records of the block.

---

## The byte count of a value block is stated by the record in front of it

**Where:** the record with tag `0x9B` or `0x9D` directly in front of an encoded value block. Most of them sit
behind the worksheet dataset descriptor, but the envelope does not depend on that: the envelope at `0x11F` of
`SysVariations/NumberOfWindows/OneEmptyWorksheet_OneMatrix.opju` follows the record `90 02 CA 50` at `0x11B`,
which is the last child of the parent description at `0xE5`.

**Shape:** the payload of that envelope is always 24 bytes. Its first eight bytes are the constant
`18 00 00 00 00 00 00 00`, and the next eight bytes are a little-endian 64-bit count of the encoded
value bytes that follow. In `OneBookOneSheetOneDoubleColumnWith7Numbers.opju` the envelope at `0x119`
announces `41 00 00 00 00 00 00 00`, which is 65: the block starts at `0x134` with the kind byte `05`
and ends at `0x175`, where the byte `02` begins the region behind the block. The eight bytes behind the
count are not a length; what they are is described in the next section.

Between the envelope and the block there is exactly one byte, always `0A`. The block itself starts with
its kind byte `04` or `05`, and the byte directly behind a block of the announced length is `00` or `02`;
the next section shows that this byte is the length of a second block.

The length field is only filled in for the element types that announce their element width in front of
the envelope. The envelopes of text columns and of single precision columns hold a filler instead, so
the blocks of those columns cannot be bounded this way and stay unknown regions.

**Parser:** `ScanRecordStream` consumes the block while it scans. `TryReadValueBlockEnvelope` recognizes the
envelope from the record itself — tag `0x9B` or `0x9D`, 24 payload bytes starting with `18 00 00 00 00 00 00 00`,
and a stated count in a plausible range — and `TryGetValueBlockSpan` confirms it against the bytes around it:
the separating byte must be `0A`, the first byte of the block must be `04` or `05`, the byte behind the block
must be `00` or `02`, and the announced range must not hold the header of another dataset. Where both agree, the
scan emits a `ValueBlockEnvelopeRecord` that carries the announced count and the block range, a one-byte unknown
region for the separating `0A`, and a single `ValueBlockRecord`, and continues at the end of the block. Doing
this during the scan is necessary and not merely cosmetic: a block of value bytes is full of coincidental
candidate records, and a resynchronization loop inside a block steps over the record behind it, which is the
parent description of the next dataset.

No second pass over the record list is needed any more. The envelope states the boundary, so the scan applies it
where it reaches the envelope, and a separate merge step would only be able to guess which of the candidate
records the scanner invented inside a block belong to it. Requiring a worksheet dataset descriptor in front of
the envelope, as an earlier version did, hid that: it bounded the blocks of worksheets only and left the block
above as one unknown region `0A 05 F1 1A E2 35 65 00 …`. Without that precondition the corpus gains three
bounded blocks of six bytes each, in `NumberOfWindows/OneEmptyWorksheet_OneMatrix.opju`,
`NumberOfWindows/OneEmptyWorksheet_OneMatrixOneWorksheet.opju` and
`NumberOfWindows/OneEmptyWorksheet_OneMatrixOneWorksheetOneNote.opju`, and no already bounded block of the
corpus changes its bounds. The record has a boundary of its own, so the byte reconstruction in
`TryCopyRecordBytes` re-adds no TLV framing for it, and the scanner no longer invents TLV records out of value
bytes: the spurious `TLV Tag=86` that used to start in the middle of the block of
`OneBookOneSheetOneDoubleColumnWith7Numbers.opju` is gone.

---

## The announced count bounds the first block, and a second, length prefixed block follows it

**Where:** behind every record that states a byte count in front of a byte block. In the corpus these are the
value block envelopes of tag `0x9B` and `0x9D` (239 and 151 of them state a count) and the record of tag `0x95`
whose payload has exactly the same envelope shape (21 of them, all stating a count).

**Shape:** the announced little-endian 64-bit count is the byte length of the first block behind the record,
not counting the single separating `0A`. The byte directly behind that block is itself a length byte `L`, and
the `L` bytes behind it form a second block. Behind the second block comes one byte and then a run of zero
bytes up to the next record. All of it holds for every one of the 411 envelopes that state a count:

1. between record and block there is exactly one byte, always `0A` (411 of 411);
2. the block starts with its kind byte, `04` for tag `0x95` and `05` for tags `0x9B` and `0x9D` (411 of 411);
3. the announced count is exactly the byte length of that block (411 of 411);
4. the length byte behind the block is `0x41` (65) in 16, `0x44` (68) in 2 and `0x57` (87) in 3 cases for tag
   `0x95`, always `0x02` for tag `0x9B`, and always `0x00` for tag `0x9D`, which means no second block at all;
5. the byte behind the second block is `0A` for tags `0x95` and `0x9B` (21 and 239 cases) but `00` for tag
   `0x9D` (151 cases) - the only deviation from the pattern. The zero run behind it is three bytes long and is
   followed by the tag byte of the next record (254 cases), or eight bytes long and closed by `0A 00` directly
   in front of the window description of the sheet (157 cases).

**Example:** in `SysVariations/NumberOfBooks/OneBookOneSheetTwoColumns.opju` the envelope `95 18` at `0x118`
announces `1C 00 00 00 00 00 00 00` = 28. The separating `0A` is at `0x132`, the block runs from `0x133` to
`0x14E` (`04 20 00 00 1A F0 3F … 05 34 00 CE FA`), the length byte `0x41` = 65 is at `0x14F`, the second block
runs from `0x150` to `0x190`, `0x191` is `0A`, `0x192`..`0x194` are zero, and the parent description of the
next dataset starts at `0x195`.

**What the second block holds:** for tag `0x9B` it is always the two bytes `01 00`, for tag `0x9D` it is empty,
and for tag `0x95` it always starts with `01 23`, the name `_MSER_STRINGS_PSET`, and the strings of the sheet.
The record of tag `0x95` is not a column record: all 21 of them sit directly behind the parent description
whose name record holds the sheet name (`Book1_A`, `Biro_A`, …), one per worksheet. In
`SysVariations/TextNumericContent/OneBookOneSheetOneColumn_FourStrings.opju` that string list is where the four
cell values of the TextNumeric column (`Müller`, `Meier`, `Schultze`, `Lampe`) are stored, which is why the
record looks like the announcement of a TextNumeric data block. The internal structure of the string list is
not decoded yet.

**Not every envelope states a count:** 68 further records of the same shape hold the filler
`22 22 22 22 22 22 22 22` in the count field instead of a length (51 of tag `0x9B`, 17 of tag `0x9D`), so the
blocks of those datasets cannot be bounded this way. The section two further down shows how their end is
computed from the items instead.

**The eight bytes behind the count** are a function of the block: for blocks shorter than eight bytes they are
the block content repeated cyclically to eight bytes (192 of the 196 cases with a count below 8), for longer
blocks they look like a checksum over it (for example `92 7E 6A DC F9 B2 8E 80`). Their meaning is still
unknown.

**Parser:** the scan bounds the blocks of tags `0x9B` and `0x9D` this way already, as described above. The
regions behind the records of tag `0x95` are not recognized as envelopes yet and are still one unknown region
each, although the same rule bounds them; the second block behind them is the first place where the strings of
a sheet can be read.

---

## The end of a value block follows from its items when the envelope states no length

**Where:** the 68 value blocks behind an envelope that holds the filler `22 22 22 22 22 22 22 22` in its count
field (51 envelopes of tag `0x9B`, 17 of tag `0x9D`), and - as a cross check - the 411 blocks that do state a
length.

**Shape:** a value block never stores the type of its items. It stores

1. the kind byte, `05` for the data of a column and `04` for the strings of a text numeric column (all 68
   filler length blocks start with `05`). The kind byte does not determine the item type: the block of a
   TextNumeric column holds both kinds, so the kind must not be tied to the type.
2. the number of items as a variable length integer, seven bits per byte, the least significant group first,
   the high bit of every byte but the last set.
3. the items.

The numeric item types store their values in runs, and every run is introduced by a control value that is read
as a variable length integer again:

* an even control value `c` announces a run of `c / 2` equal values, and the value itself is stored once;
* an odd control value `c` announces a run of `c / 2 + 1` different values.

A control value of zero, and a run that would walk past the number of items, does not occur in the corpus. How
the values themselves are stored depends on the item type:

* **Text** (base `0x21` or `0x20`, width `0x32`) does not use runs at all: it stores exactly one length prefixed
  string per row, the length byte below `0x80`, an empty cell is the length `00`.
* **Single** (base `0x03`, width `0x04`) stores the four raw bytes of every value. A run of equal values stores
  those four bytes once, a run of different values stores `4 * count` raw bytes with no marker byte in front of
  them.
* **Double** (width `8`) introduces a run of equal values by one marker byte: `0x65` is an empty cell with no
  further bytes, every other tag satisfies `(tag - 8) % 9 == 0` and `(tag - 8) / 9` is the number of stored
  high order bytes of the value (one to eight). A run of different values starts with `0x0C`, and behind it
  every value is the difference to the previous one: one pair byte introduces two values, the low nibble the
  first, and the three low bits of a nibble are the byte count of the difference, one more when the fourth bit
  of the nibble is set.
* **Integers** (width `1`, `2` or `4`) store their values with a width dependent encoding, in runs of equal values
  and in runs of different ones alike. The section "Integer values are stored with a width dependent encoding" at
  the end of this document describes it and shows the evidence.

**The type of the items comes from the parent description in front of the envelope.** The record of tag `0x85`
with a payload of one byte (signed) or three bytes (unsigned) announces the width of an element, the payload
being one of `01`, `02`, `04`, `08`, `0x0A`, `0x10`, `0x32`. Tag `0x85` is used for other properties as well -
the float `1.0` is stored as `85 02 F0 3F` - so the payload has to be checked. In front of the width record
stands the type header: a record of tag `0x81` or `0x86` with at least four payload bytes whose third is `03`
announces the base type in the first and the sub type in the second payload byte, while a record of tag `0x82`
or `0x87` with three payload bytes whose second is `03` announces the sub type only and leaves the base type
open. The mapping is: width `8` with base `0x01` or `0x10` and sub type `0x40`..`0x6F`, or with no base type
and sub type `0x50` or `0x60`, is a Double; (`0x21`, `0x32`) and (`0x20`, `0x32`) are Text; (`0x21`, `0x0A`) is TextNumeric;
(`0x03`, `0x04`) is Single; (`0x01`, `0x10`) is a complex number; (`0x01`, `0x04`), (`0x03`, `0x02`) and
(`0x21`, `0x01`) are the signed or unsigned integers of width 4, 2 and 1. The rule covers the corpus well: all
68 filler length blocks get a usable item type, while of the 411 blocks
that state a length 36 have no plausible width record in front of them and 36 more classify as unknown -
which does not matter, because the envelope bounds those.

**What is behind the block** is fixed per envelope tag, which is how the walking rules were checked for the
blocks without a stated length. Behind a block of tag `0x9B` always come the four bytes `02 01 00 0A`, behind a
block of tag `0x9D` always the two bytes `00 00`, and behind the single block of tag `0x8B` the same two bytes;
all of them are followed by zero padding, and at the end of a data column section by the terminator
`00 00 00 00 00 0A 00` described in the next section. All 563 blocks of those three tags follow this pattern.
A record tag is never zero, so skipping the padding cannot run into a record. The region behind a block of tag
`0x95` is the string pool of the sheet, a length prefixed run closed by `0A`, and is not decoded.

**Verification:** walking the items reproduces the end announced by the envelope wherever both are available.
Reading every data column of the corpus (see the next section) yields 607 value blocks, 509 of them bounded by
the count of their envelope and 98 bounded by their items alone: 44 Text, 26 Single and 28 integer blocks. All
509 walked blocks agree with their envelope, and every one of the 98 blocks without a stated length ends exactly
where the fixed region behind it begins. `SysVariations/DeserializedDataType/OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju`
shows the whole chain: the parent description at `0xE5`, the envelope of tag `0x9B` at `0x116` with the filler in
its count field, the block `0A 05 27 4E 00` from `0x130` to `0x135` - 39 items, one run of 39 equal values, the
value stored as the single byte `00` - and the region `02 01 00 0A` from `0x135` on.

**Parser:** `ReadValueBlock` reads the kind byte and the item count, `GetItemDescriptor` determines the item
type from the children of the parent record, and `WalkValueBlockItems` walks the runs of Text, Single, Double
and integer items. When the envelope states a length and the walk agrees, the block is bounded by both; when
they disagree an `InvalidDataException` is thrown. When the envelope states no length and the encoding of the
items is not self-terminating - TextNumeric, complex numbers, or a descriptor that could not be read - a
`NotSupportedException` is thrown instead of guessing the end.

**Complex values:** the `NumericComplexContent` systematic variations show that the same block holds both components,
not separate blocks. A blank run uses `65 64` after its row control; for example, the empty 39-row column is
`05 27 4E 65 64`. A repeated nonblank run stores two compact doubles, real then imaginary: `0C 23 F8 86 40
23 38 8F 40` represents six copies of `(735, 999)`. A literal run starts with `0C` and compresses twice the row
count in one double prediction stream, alternating real and imaginary values. The sparse, varying and repeated fixtures
and the existing complex worksheet and matrix datasets confirm these interpretations. Blank components are represented
as NaN, and the original framed bytes remain available. Complex blocks still rely on the envelope for framing; the
complex decoder checks that the runs consume the complete frame.

---

## The data column section holds all data columns of the project

**Where:** behind the project description records. `ParseIntoRecords` calls `ReadDataColumnSection` once, at the
offset of the first data column, and that one call reads every data column of the project.

**Shape:** the data columns follow each other directly, separated only by a run of zero bytes, and a fixed
terminator closes the section:

```text
DataColumnSection := Padding? DataColumn ( Padding DataColumn )* Padding Terminator
DataColumn        := ParentDescription Envelope ValueBlock RunBehindBlock Padding
RunBehindBlock    := LengthByte <that many bytes> SeparatorByte
Terminator        := 00 00 00 00 00 0A 00
```

**The break criterion:** a record tag is never `00`, so the first non-zero byte behind a data column is either the
tag of the parent description of the next column or `0A`, which can only be the `0A` of the terminator - the five
zero bytes in front of it are part of that terminator. Nothing else can follow a data column, so the section is
read column by column until the terminator is reached, without any resynchronization. The 13 projects of the corpus
without a data column hold the terminator alone.

**Padding and runs:** the run behind a block is `02 01 00 0A` behind an envelope of tag `0x9B`, `00 00` behind tag
`0x9D` and behind the single envelope of tag `0x8B`, and the length prefixed string pool of the sheet behind tag
`0x95`. The padding behind that run is three bytes for tags `0x9B` and `0x95` and two bytes for tags `0x9D` and
`0x8B`, both in front of the next column and in front of the terminator.

**Example:** in `SysVariations/DeserializedDataType/OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju`
the parent descriptions of the columns Book1_A, Book1_B and Book1_C start at `0xE5`, `0x13C` and `0x18B`. Behind the
block of the last column come the run `00 00` at `0x1D6` and the padding `00 00` at `0x1D8`, the terminator runs
from `0x1DA` to `0x1E0`, and the window description of the sheet starts at `0x1E1`.

**Envelope tags:** of the 607 value blocks of the corpus 343 sit behind an envelope of tag `0x9B`, 219 behind
`0x9D`, 44 behind `0x95` and one behind `0x8B`. That single one is at `0x171` of
`SysVariations/ValueType/OneBookOneSheetThreeDoubleColumns_Numeric_Binary_Numeric.opju`, in front of the block of
the only dataset whose element width record has three payload bytes (`85 03 01 00 08`), i.e. the dataset with an
unsigned element type; behind its block the run is empty, exactly as behind tag `0x9D`.

**Number of columns:** the projects of the corpus hold 0 data columns in 13 files, 1 in 124, 2 in 16, 3 in 33, 4 in
7, 5 in 18, 6 in 2, 7 in 1, 8 in 2, 9 in 13, 10 in 1, 12 in 1, 24 in `WksThreeGroups.opju` and 36 in
`WksDifferentDiagramAssoc.opju`.

**Parser:** `ReadDataColumnSection` loops over `ReadDataColumn`, which reads one parent description, its envelope,
the value block and the run behind the block. `ReadRunBehindValueBlock` checks the length, the content and the
separator byte of that run against the tag of the envelope and throws an `InvalidDataException` for any other
shape. The padding and the terminator are emitted as one unknown region so that the record list stays an exact
partition of the file.

---

## Integer values are stored with a width dependent encoding

**Where:** the runs of the 28 integer value blocks of the corpus (element width `1`, `2` or `4`). None of them
announces a byte count in its envelope, so their end has to follow from the items alone.

**Shape:** the encoding of a value depends on the element width, and it is the same for the single value of a run
of equal values and for every value of a run of different values:

| element width | encoding of one value |
|---|---|
| 1 | the raw byte |
| 2 | the two raw bytes, little endian |
| 4 | a variable length integer, seven bits per byte, the least significant group first |

**Example:** `Matrix2x3OfDifferentTypes.opju` has one column of every numeric type, all with six rows and the run
control value `0B`, which announces six different values. The values of the Int16 column are the twelve bytes
`0B 00 0C 00 15 00 16 00 1F 00 20 00`, and those of the SByte column are the six bytes `0B 0C 15 16 1F 20`. The
Int32 column stores the varints `16 18 2A 2C 3E 40`; zigzag decoding yields `11, 12, 21, 22, 31, 32`. UInt32 uses
ordinary unsigned varints.

**Signedness and empty cells:** `WksDifferentNumericColumns.opju` confirms that `FF FF` is the valid Int16 value `-1`
and the valid UInt16 value `65535`; it also stores signed Int32 `-1` as zigzag varint `01`, and UInt32 maximum as
`FF FF FF FF 0F`. These all-ones values must not be converted to NaN. In `RepresentationOfNaN.opju`, empty cells in
the integer columns are encoded as zero, while the double column's blank is NaN. The fixtures therefore support zero for
those integer blanks, not an all-ones missing-value convention. The six `NumericByteContent`, `NumericSByteContent`,
`NumericUInt16Content`, `NumericInt16Content`, `NumericUInt32Content`, and `NumericInt32Content` systematic variations
also show zero padding after the populated extent. In their dataset headers the one-byte `84` candidate equals the last
populated row index plus one; it is absent for the empty column. Leading zeros are numeric, and zeros after this marker
are empty padding. The evidence does not establish larger marker encodings or the meaning of absent markers in all layouts.
The marker interpretation is applied to worksheet datasets only; matrix datasets are not covered by these variations.

The `NumericInt32Content` fixture `OneBookOneSheetOneColumn_5RowsAt14.opju` disagrees with its description: rows 16 to 18
are all encoded as the zigzag varint `FF FF FF FF 0F`, which decodes to -2147483648, rather than three distinct values.

**Verification:** every one of the 28 integer blocks walks to exactly the byte where the fixed region behind its
block begins, and the 509 blocks that do state a byte count agree with their envelope.

**Parser:** `WalkValueBlockItems` frames integer runs by the element width. `DecodeIntegerItems` reads 8-bit values as
raw bytes, 16-bit values as little-endian signed or unsigned integers, and 32-bit values as unsigned varints or signed
zigzag varints. It preserves all-ones values and converts zero padding after the known populated extent to NaN, rejecting
nonzero padding; an element width other than `1`, `2` or `4` throws an `InvalidDataException`.

---

## The image table indexes the preview images of the project

**Where:** the eight bytes behind the `PrvwOPJU` marker record announce the absolute offset of the image table. The table
stands near the end of the file and the images it lists stand in front of it: in every one of the 226 files of the
corpus that have a table, the last image ends between `0xCD` and `0x3D0` bytes in front of the table, and between the
table and the end of the file stand between `0x6C` and `0x1871` bytes.

**Shape:** the table is 16 header bytes followed by 16 bytes per image:

| offset in the table | content |
|---|---|
| 0 | the number of images, 64 bit little endian |
| 8 | four bytes that hold zero in every file of the corpus |
| 12 | the byte count of the entries, always 16 times the number of images |
| 16 + 16\*i | the absolute offset of image *i*, 64 bit little endian |
| 16 + 16\*i + 8 | the length of image *i*, 64 bit little endian |

Nothing in front of an image announces it, so the pointer of the marker record is the only way to find the images. Every
entry frames a complete PNG image: it starts with the signature `89 50 4E 47 0D 0A 1A 0A` and ends with the IEND chunk
`00 00 00 00 49 45 4E 44 AE 42 60 82`.

**Example:** the table of `OneWorksheet.opju` at offset `0x3985` is `01 00 00 00 00 00 00 00 00 00 00 00 10 00 00 00
CC 09 00 00 00 00 00 00 EB 2E 00 00 00 00 00 00`: one image, `0x10` bytes of entries, the image at `0x9CC` which is
`0x2EEB` bytes long.

**The entries need not be in file order:** in 10 files of the corpus the entries are not sorted by their offset, e.g.
`TwoWorksheets.opju` or `SysVariations\NumberOfWindows\OneEmptyWorksheet_OneMatrix.opju`. The images of one project
never overlap, and they are not adjacent to each other: consecutive images stand between `0x6E3` and `0x27E2` bytes
apart, so the bytes between two images belong to other records of the file.

**Verification:** 226 of the 233 files have a table; the other 7 hold only notes or folder windows and their pointer is
zero. The tables list 257 images in total, at most 9 in one file (`Matrix2x3OfDifferentTypes.opju`). Every entry of
every table frames a PNG image, no two entries of a table overlap, and every image stands behind every record that the
sequential read produces.

**Parser:** `ReadImageTable` reads the table and throws an `InvalidDataException` for a non-zero reserved field, for a
byte count of the entries that does not match their number, for an entry that does not frame a PNG image, and for
overlapping entries; a zero pointer is a missing table and is accepted. It returns the images as `PngRecord`s whose
payload is a complete PNG file, sorted by ascending offset, and the table itself as an `ImageTableRecord`. The images
are appended where the window section meets them (see the section about the window section); `AppendImageTableRecord`
appends the table behind the records of the sequential stream, and a file that stores its image table inside the region
the sequential read covers is rejected, because those bytes would then belong to two records.

---

## The window section follows the data column section

**Where:** at the first byte behind the terminator of the data column section. `ParseIntoRecords` calls
`ReadWindowSection` at that offset, so the section is entered without searching for it.

**Shape:** the section either starts with the description of a window or is empty:

```text
WindowSection := WindowDescription | Terminator
Terminator    := 00 00 00 00 00 0A 00
```

**The criterion:** in 226 of the 233 files of the corpus the byte behind the data column terminator is the tag `0x80`
of a window description, whose declared length is between `0x73` and `0x7f`. In the remaining 7 files that byte is
`00`, and a record tag is never `00`, so those seven bytes can only be the padding and the terminator of an empty
section: the terminator is a *generic* section terminator and not something the data column section introduced. The 7
files are `SysVariations/NumberOfFolders/{NoFolder,OneFolder,TwoFolders,TwoFoldersOneSubfolder,TwoFoldersTwoSubfoldersOneSubfolder}.opju`
and `SysVariations/NumberOfWindows/{OneNote,TwoNotes}.opju` - the windows of those projects are folders or notes, and a
notes window has no description with a name field (see the notes section above).

**Evidence for the generic terminator:** in the five folder projects the empty window section is followed by
`00 0A 00 00 00 00 0A 00` and by the project tree section of the folders, which starts with
`80 13 9D 10 <GUID> <GUID> B5 0B "ResultsLog" 00 0A` and is itself closed by the same seven terminator bytes.

**Framing of a description:** the tag is `0x80` in all 226 descriptions, and their declared lengths are `0x73` (19
times), `0x76` (16), `0x77` (157), `0x79` (4), `0x7A` (4), `0x7E` (2) and `0x7f` (24). Every one of them is above
`MaxTLVLength` (`0x60`), which is what tells a window description apart from a plain record at that place. The payload
is the name field `<field length> 00 00 <name>` - the field length counts its own two zero bytes but *not* its length
byte, so the field spans `field length + 1` bytes - then the child records, then the trailing block. The name bytes are
printable ASCII in every description.

**The child run:** the descriptions hold 6, 7, 8 or 9 child records (8 in 223 of them). Their run ends at the first
byte that cannot start a plain record which still fits into the description: in 225 descriptions that byte is not a
record tag at all, and in `OneWorksheetWithTwoSheets.opju` it is the tag `0x86` whose length byte `0xC0` would extend
past the description boundary. That final remainder is retained as an `UnknownRegionRecord`, not treated as a valid
child. Child records with a proven parent boundary may use the full byte-sized length; a child that exceeds that
boundary still throws except for this window-description remainder. The trailing block is 23..52 bytes long (25 bytes
in 218 descriptions) and always closes with the record `<0x8B|0x9B> 04 FF 7F 00 00`, i.e. with the six closing bytes
already described in the section about the long name of a window.

**Every window is closed by its preview image:** no byte in front of a description announces the next one - neither the
description nor any record behind it holds an offset or a length that points further - so the image table is the only
landmark that leads on from one description to the next. A window entry and the section are

```text
WindowEntry := WindowDescription Content PreviewImage 0A
WindowSection := ( WindowEntry+ Terminator ) | Terminator
```

The table holds exactly one entry per window description: the 226 projects with window descriptions have 257
descriptions and 257 images, and the 7 projects without descriptions have no image table at all. The *k*-th description
in file order is closed by the *k*-th image **in offset order** - the order of the table entries is not the order of
the windows, so the entries have to be sorted by their offset first. In
`SysVariations/NumberOfWindows/OneEmptyWorksheet_OneMatrixOneWorksheet.opju` the table lists the offsets `0x5DEA`,
`0x826` and `0x3B6E`, while the descriptions stand at `0x14C`, `0x33C5` and `0x5643`: sorted, the image at `0x826`
closes the description at `0x14C`, the image at `0x3B6E` closes the one at `0x33C5`, and the image at `0x5DEA` closes
the one at `0x5643`.

**Verification of the rule:** for every one of the 257 windows, the image that closes its description stands behind the
end of the description, the byte behind the image is the image end marker `0A`, and the next description starts exactly
one byte behind that marker. After the last image of a project no further description appears, and all 226 projects
hold the eight bytes `0A 00 00 00 00 00 0A 00` there: the end marker of the last image followed by the generic section
terminator. The last image of a project always ends between `0xCD` and `0x3D0` bytes in front of the image table, so
the table always stands behind the terminator of the window section.

**The content between a description and its image** is between `0x662` and `0x2764` bytes long and is not framed: it
starts with the long name and comment block `<length byte> <long name> 0D 0A <comment> 00 0A` and continues with storage entries that
are not TLV records in the sense of the sequential read, e.g. `1B 01 0B "SYSTEM" ...` or `C4 01 01 0B "Script" ...`.
That region is therefore reported as an unknown region until its framing is known.

**Parser:** `ReadWindowSection` walks the windows of the section. It accepts the terminator of an empty section, and
otherwise calls `ReadWindowRecord` for every window, consumes the preview image that closes it and continues behind the
`0A` behind that image. It throws an `InvalidDataException` if a window description has no preview image left, if the
preview image of a window stands inside its description, if the byte behind a preview image is not `0A`, if the section
is not terminated behind the last preview image, or if the section closes before all preview images of the project are
used. `ReadWindowRecord` itself throws for a declared length that is not
above `MaxTLVLength` or is above `MaxParentLength`, for a payload that does not start with the name field, for a name
that does not fit or holds a non printable byte, for a description with fewer than four child records, for a trailing
block shorter than its closing record, and for a description that does not close with `<0x8B|0x9B> 04 FF 7F 00 00`.
A window becomes a `WindowRecord` holding the name and its child records, and its preview image is emitted as a
`PngRecord` at the place where it closes the window, so the record list stays an exact partition of the file in
ascending offset order. The terminator of the section is emitted as an unknown region. The resynchronizing reader of
the old parser recognizes the same records wherever it meets them (see the section about window description records).

## The note and folder section holds the notes, the results log entry and the project tree

**Where:** at the first byte behind the window section. `ParseIntoRecords` calls `ReadNoteOrFolderSection` at the offset
behind the last record of the window section, so the section is entered without searching for it.

**Shape:** the section holds one entry per notes window, then the entry of the project in the results log, then its
terminator, then the project tree:

```text
NoteSection   := SeparatorRun* NoteEntry* ResultsLogEntry Terminator TreeBlock
SeparatorRun  := <zeros> 0A
NoteEntry     := 80 <len> <payload[len]> <nameLen> <name> 00 <textLen> <text> 00 0A <block[63]>
                  payload[0] = 01, payload[len-1] = 93 | 96
ResultsLog    := 80 <len> <payload[len] = 9D ... B5> 0B "ResultsLog" 00 0A 01 00 0A
Terminator    := 00 00 00 00 00 00 0A 00
TreeBlock     := <u32 length> 0A 80 06 04 DE 36 10 03 89 <content>
```

All 247 projects of the corpus walk that grammar exactly, and every one of them holds exactly one results log entry and
exactly one project tree. Only the four projects
`SysVariations/NumberOfWindows/{OneNote,TwoNotes,OneEmptyWorksheet_OneNote,OneEmptyWorksheet_OneMatrixOneWorksheetOneNote}.opju`
hold notes entries - five notes in total.

**The criterion for another notes entry:** as in the data column section a record tag is never `00`, so a `00` byte at
the place of a tag can only be the padding of the terminator that closes the section. A description whose payload starts
with `01` is a notes description, and the description of the entry in the results log is the only one of the section
whose payload starts with `9D`; that is what ends the run of notes entries without searching.

**The separator runs in front of the section are not counted:** the projects hold three or four of them - the two
projects of the `NumberOfFolders` folder and `OneWorksheet.opju` hold three, `TwoNotes.opju` holds four - so the parser
skips separator runs until a record follows instead of calling `TrySkip000ASeparator` a fixed number of times. Calling
it a fixed number of times is also what made the two calls in front of the data column section and in front of the
window section swallow the terminators of those two sections: the runs `00 00 00 00 00 0A` and `00 00 00 00 00 00 0A`
that `NoFolder.opju` holds at `0xE5` are the data column terminator and the window section terminator, and only the
section readers themselves tell a terminator from a separator, because only they know how many zero bytes a terminator
of their section carries.

**The declared length of a notes description is short by one byte:** the tag byte of the name record behind the
description is the last byte the declared length counts, exactly like the length byte of a parent record counts one
byte more than its payload. In `SysVariations/NumberOfWindows/OneNote.opju` the description at `0xFB` declares `0x3F`
bytes, its payload starts `01 1A 80 01 1A 80 06 ...` and ends with `... 92 50 93`, so the name record `93 06 "Lenja" 00
0A` starts at the last declared byte. The five notes of the corpus declare 61, 63, 63, 64 and 67 bytes - all of them
below `MaxTLVLength`, so the length rule of a window description does not apply here. The tag of the name record is
`93` in four notes and `96` in one.

**Name and text of a notes window:** both are framed by their byte count alone, which counts the terminating `00` byte,
and both are closed by a single `0A` byte. The text keeps the line breaks it holds in the file: the text of the note
`Lenja` in `OneNote.opju` is `Kassel 0D 0A This is the note window L_e_n_j_a 0A This is content inside the notes
window: 0D 0A Here a second line.`, i.e. CRLF and LF are mixed. The names of the five notes are `Lenja` (four times)
and `Lissabon`.

**The block that closes a notes entry** has no byte count of its own. In all five notes of the corpus it holds the same
63 bytes `3D 9F 11 11 11 02 10 00 ... 00 00 00 0A`, which start with `3D` and are closed by `00 0A`, so the parser
frames the block by that length and by its first and last bytes.

**The entry in the results log** is the last entry of the section. Its description counts its payload exactly - in
contrast to a notes description - and its payload starts with `9D` and ends with `B5`, holding two identical 8 byte
identifiers of the project. The description declares 19 bytes in 245 of the 247 projects and 18 bytes in
`SysVariations/NumberOfSheets/OneBookOneSheetTwoColumns_1MoreSheet.opju` and
`SysVariations/SpreadColumnType/OneBookOneSheetThreeDoubleColumns_X_Y_Subject.opju`. Behind the description stand the
name and the text, and neither has a record tag: `0B "ResultsLog" 00 0A` and `01 00 0A`, so the name is `ResultsLog` and
the text is empty in every project of the corpus. This is the record the section about the window section already
reported as `80 13 9D 10 <GUID> <GUID> B5 0B "ResultsLog" 00 0A`.

**The terminator of the section** is eight bytes: six `00` bytes, a `0A` and a `00`. The generic section terminator of
the data column and window sections carries only five `00` bytes before its `0A`, so the two are told apart by the
number of zero bytes in front of the `0A`.

**The project tree names the folders and the sheets of the project.** It is the only place that lists the folders and
the books, matrices, graphs and notes they hold, so it is also the place where the sheet names of a project are
declared; its entries are described in the section "Project tree: folder entries and their file entries". The block is
introduced by its byte count as a 32 bit little-endian integer, a `0A` byte and the marker
`80 06 04 DE 36 10 03 89`. Like the length byte of a parent record, the byte count counts one byte more than the run
behind it, so the block ends at `length field offset + 1 + declared length`.

**Evidence for that framing:** in every project that holds an image table, the byte the byte count announces is exactly
the offset the pointer of the preview record announces for the table - 226 of the 247 projects of the corpus, all of
them without exception. The 21 projects without an image table are the projects whose windows are notes or folders
only; their tree ends inside the zero padding in front of the records that close the file, e.g. the tree of
`SysVariations/NumberOfFolders/NoFolder.opju` starts at `0x128`, declares `0x4D` bytes and ends at `0x176`, where the
records that close the file begin.

**Parser:** `ReadNoteOrFolderSection` skips the separator runs, reads the notes entries until the padding of the
terminator or the results log entry follows, reads the results log entry, requires the terminator and reads the project
tree. It throws an `InvalidDataException` if a notes description is truncated, does not start with `01`, is not followed
by the name record `93` or `96`, or if its name, its text or its closing block does not have the described shape; if the
description of the last entry does not start with `9D` and end with `B5`; if that entry is not named `ResultsLog`; if the
terminator is missing; or if the byte count of the project tree does not frame a block that stays inside the file, is
not introduced by `0A` or is not followed by the marker. A notes entry becomes a `NoteRecord` holding the name and the
text of the window, the results log entry a `ResultsLogRecord`, the terminator a `NoteSectionTerminatorRecord` and the
tree a `ProjectTreeRecord` whose payload holds the unread entries of the block. Every record spans the whole bytes of
its entry, so the record list stays an exact partition of the file in ascending offset order.

---

## The dataset description tells a worksheet column from a matrix sheet

**Where:** the child records of the parent record that stands in front of the 24 byte envelope of a value block. The run
of children that describes the dataset starts at the element width record and ends at the dataset descriptor, which is
the record the section "Worksheet dataset descriptor (dataset header)" describes.

**Shape:** the description is the run

```
85 <len> <width ...>      the element width record
[ 91 | 90 | 8F  01 xx ]   an optional marker, one byte of payload
[ 82 | 97 | 96 | 95 ]     the name record, the name as UTF-8 text
<descriptor>              the dataset descriptor, 2 or 4 bytes of payload
[ 82 01 02 ]              occasionally a further record behind the descriptor
```

The tag of the marker and of the name record follows the length of the width payload: the one byte width is followed by
the marker `91` or - when no marker stands there - by the name `97`, the two byte width by `90` or `96`, and the three
byte width by `8F` or `95`. Where a marker stands, the name record always has the tag `82`. The three byte width record
announces an unsigned element type; its payload is the width, `00` and `08`.

**Evidence for that framing:** all 607 datasets of the 247 projects of the corpus follow it, with the name record tagged
`82` 298 times, `97` 266 times, `96` 32 times and `95` 10 times. The marker payload is not limited to a small range -
the values `01` to `09`, `0A`, `0B`, `0D`, `0F`, `11`, `13`, `14`, `15`, `17`, `1C` and `1D` occur - so the marker is only
framed by its tag and its one byte length, not by its value. Because the tag `0x85` is used for other properties too, the
width record is recognized by a plausible element width only: the payload is one byte of `01`, `02`, `04`, `08`, `0A`,
`10` or `32`, or two bytes `08`/`0A` followed by `14` or `16`, or three bytes `01`/`02`/`04` followed by `00 08`. The
float `1.0` stored as `85 02 F0 3F` is thereby excluded.

**The kind of the dataset comes from the descriptor:** the second byte of its payload is `0x10` for a worksheet column
(592 datasets) and `0x50` or `0x51` for the cells of a matrix sheet (15 datasets). The first byte is one of `0xC8`,
`0xCA` and `0xE8` in every dataset. No other value occurs in the corpus, so a dataset whose descriptor announces another
value is rejected rather than guessed.

**The name of the dataset names its window, its column and its sheet.** A worksheet dataset is named
`book_column`, e.g. `Book1_A`, and the number behind an at sign selects the sheet of the book, e.g. `Book1_A@2` is the
column A of the second sheet of `Book1`; without the at sign the sheet is the first one. All 592 worksheet names of the
corpus hold exactly one underscore and follow that pattern. A matrix dataset is named after its matrix - `MBook1`,
`MDouble`, `MChar`, `Aachen`, ... - and none of the 15 names of the corpus holds an underscore or an at sign; the at sign
suffix of a matrix name is documented by the reader of the older `.opj` format, but is not used in the corpus.

**The datasets of one book are contiguous, and their sheet numbers do not decrease.** In every project of the corpus
that holds worksheet datasets, the datasets of one book follow each other and the sheet numbers within a book never go
down, so reading the datasets in file order is enough to assemble the books and their sheets. The four projects with more
than one sheet are `OneWorksheetWithTwoSheets.opju` and the variations
`SysVariations/NumberOfSheets/OneBookOneSheetTwoColumns_{1MoreSheet,2MoreSheets,3MoreSheets}.opju`; a sheet number that no
dataset uses yields an empty sheet.

**Parser:** `ParseDataSetToDOM` reads the description with `ReadDatasetDescription`, splits the dataset name into window,
column and sheet number and inserts the column into the DOM: a worksheet dataset becomes a `SpreadColumn` of the `Sheet`
of the `Book` it names, a matrix dataset becomes a dataset of the `Matrix` it names and pads the sheets of that matrix up
to the announced sheet number. The value block itself is kept as it is encoded - its bytes, its element width and its
item count are stored on the column - because decoding the items into cell values is a separate pass. It throws an
`InvalidDataException` if the parent record holds no plausible element width record, if the name record is missing, empty
or holds a control character or invalid UTF-8, or if the descriptor is missing, does not have the described shape or
announces a dataset kind other than `0x10`, `0x50` and `0x51`.

---

## The application marker of a window description names the kind of the window

**Where:** among the child records of a window description (see the section "The window section follows the data column
section"). This refines the section "Graph windows", which uses the same child only to tell a graph from the rest.

**Shape:** every one of the 257 window descriptions of the corpus holds exactly one child whose payload ends with the
ASCII text `ORIGIN`, the name of the application that wrote the project. The payload of that child decides the kind of
the window:

```text
83 0D 05 00 04 00 02 11 11 ORIGIN      worksheet window   (240 descriptions)
83 0D 04 00 03 00 02 11 11 ORIGIN      matrix window      ( 15 descriptions)
81 06                                  graph window       (  2 descriptions, the payload is the text alone)
```

**Verification against the datasets:** the 15 matrix markers belong to exactly the 15 windows whose names are the names of
the matrix datasets, and the 240 worksheet markers belong to the 227 windows whose names are the names of the books of the
datasets and to the 13 windows of worksheets that hold no column at all (`Biro`, `Mira`, `Annika`, `Quark`, ... in the
variations of `SysVariations/NumberOfWindows`). No window description contradicts the datasets, and no dataset announces a
window that has no description. A notes window has no description with a name field and therefore never appears here.

**The dates of the window stand inside its description:** the child with tag `0x86` holds one or two little-endian doubles
that are *Julian day numbers* - `2440587.5` is the Julian day number of the unix epoch. In 253 descriptions the child is
`86 10 <creation> <modification>`, in one description it is `86 08 <creation>`, and the two graph windows hold the two
doubles in a child `85 11 <one byte prefix> <creation> <modification>`. The decoded values are plausible editing
timestamps, e.g. the window `Book1` of `DateTimeColumns.opju` is created at Julian day `2460629.768831` and modified at
`2460629.772199`. The stored value names no time zone, so the parser reports the timestamp with the zero offset. In
`OneWorksheetWithTwoSheets.opju` the child run of the description of `Book1` ends in front of the dates record - its
length byte is `0xC0`, far above `MaxTLVLength` - so that window keeps no date.

**The remaining children are not interpreted:** the first child (`0x8F`..`0x95`, 12 or 15 bytes), the second
(`84 05` or `81 05`), the one behind the application marker (`81 0C`) and the last one (`81 08`) are the same in nearly
every description - `81 0C` holds the six 16 bit values `300, 70, 25600, 0, 600, 600` in 255 descriptions and
`3000, 70, 25600, 0, 600, 600` in the two graph windows - so they carry the default layout rather than per window
metadata. The long name and the comment of a window do **not** stand inside the description: their block begins at the
first byte behind the description (see the section "Long name and comment of a window"), so `ParseWindowRecordToDOM` does
not read them.

**Parser:** `ParseWindowRecordToDOM` reads the kind of the window from its application marker and either creates the
object of the window - an empty `Book` for a worksheet without columns, a `Graph` for a graph window - or refines the
`Book` or `Matrix` that the datasets announced, setting its name, its creation and modification date and the description
record it was built from. It throws an `InvalidDataException` if a description holds no application marker or holds it
more than once, if the marker has a shape other than the three above, or if the dates record has a length other than the
three above or holds a value that is not the Julian day number of a plausible date.

---

## The designations of the columns of a sheet follow the page section of that sheet

**Where:** the area of a worksheet window behind the description of one of its sheets (see the sections "The window
section follows the data column section" and "Sheet name marker of a sheet without columns"). This is the region the
older section "Column value type in the worksheet column designation region" describes from the point of view of the
resynchronizing parser; here it is walked linearly.

**Shape:** behind the name record of the sheet stands the page section of the worksheet, a block that is not decoded
yet. It is closed by the fixed 29 byte sequence

```text
FF AB 11 02 F7 01 0F 01 00 07 42 FF FF FF FF 0A 00 21 01 FF 01 00 2F 01 00 01 00 39 50
```

behind which follow thirteen zero bytes and a single `0A`. The designations of the columns start there and follow one
another without any gap, so the number of columns the sheet description announces (see the section "Sheet name marker of
a sheet without columns" for that count) is the break criterion of the section. A designation is a parent record whose
byte count counts one byte less than the record really is: the byte behind the counted content is the tag of the long
name field, which belongs to the designation although it stands outside the byte count.

```text
80 <len>                    the designation; <len> counts the content only
01 10 80 03 <o> 00 <f>      the header of a populated column, 7 bytes
07 10 01 00 00 <o> 00 <f>   the header of an empty column, 8 bytes
<child records>             the row count, the name, the descriptor and the formats of the column
BF BF BF BF BF BF           closes the metadata of the designation
<long name field>           the field whose tag byte the byte count left out
```

The ordinal `<o>` counts the worksheet columns of the file as a whole, not the columns of the sheet, and observed
flags `<f>` are `03`, `09`, `0B`, `89` and `8B`; the flag is retained without inferring additional semantics. Of the 695
designations of the 247 projects of the corpus, 514 carry the seven byte header and 181 the eight byte one, and all 695
are closed by the six `BF` bytes. The bytes behind those six `BF` bytes up to the long name field are not records and
are skipped.

**The long name field** begins at the tag byte the byte count left out. Behind the tag comes the byte count of a metadata
block - `00` for the default formats, in which case the record `84 01 08` stands directly in front of the tag - then a
single `0A`, the byte count of the text block, the byte count of the text itself, the text with its terminating zero
byte and the closing sequence `0A 00`. The text holds the long name, the unit and the comment of the column, separated by
a carriage return and a line feed. A text block length of `00` means that the column carries none of the three texts.
One additional empty-field shape is `A2 00 00 00`; the parser accepts it only with the verified zero bytes following
the zero metadata length.

In the date-column comments of `DateTimeColumns.opju` and `WksDifferentColumnTypes.opju`, the text block contains the
three-byte sequence `C1 59 07` where the displayed comment has `YYYY`. The inner text length ends immediately before this
token, while the outer length still frames the complete text and its NUL terminator.

**Parser:** `ReadColumnDesignations` locates the page section trailer, verifies the thirteen zero bytes and the `0A`, and
reads exactly the announced number of designations. `ReadColumnDesignation` rejects a designation that does not start
with `80`, that has a byte count below 9, that holds neither header form, that has a flag other than the five above, or
whose child records reach behind the content. `ReadColumnLongName` uses the outer length to bound the complete field,
accepts the observed `C1 59 07` date-format token in addition to ordinary length-matched text, and rejects other
inconsistent lengths or fields not closed by a zero byte and `0A 00`.

---

## The number of rows of a column stands in front of its name record

**Where:** the first child record of a column designation (see the section above). This refines the observation of the
`SysVariations` findings file, which calls the same record a "row marker" and only knows the one byte form.

**Shape:** the child records of a designation begin either with the row count record or with the name record:

```text
81 <len> <rows>       the row count, a little-endian integer of <len> bytes
<name record>         the name of the column
```

The row count record occurs in 481 of the 695 designations of the corpus - 479 with a one byte count, one with two bytes
and one with three bytes - and the remaining 214 designations hold the name record directly behind the header. The
counts that occur range from 1 to 66000 in 18 distinct values.

**The name record is found by its position, not by its tag.** It is the first child that is not a row count record, so
it stands directly behind the header or directly behind the row count record. Its tag is one of `81`, `82`, `83`, `87`
or `88`, and its payload is one byte holding the name of the column or two bytes holding the plot role in front of the
name. In the corpus the two byte form occurs as `82 02` 261 times and as `87 02` 44 times, the one byte form as `83 01`
218 times, as `88 01` 170 times, as `81 02` once and as `81 01` once. The position decides, because tag and length alone
cannot tell the two records apart: `81 01 27` is the row count 39, while `81 01 42` is the name `B`.

**Verification against the fixtures:** the row counts are the row counts of the columns. The reference fixture of
`SysVariations/TextContent` announces 39 rows in its description text and holds `81 01 27`, the fixture
`OneBookOneSheetTwoTextColumns_300Rows.opju` holds `81 02 2C 01`, and `OneBookOneSheetTwoTextColumns_66000Rows.opju`
holds `81 03 D0 01 01`. Treating the row count as a name record is exactly what made the last two fixtures fail: their
name record is `81 02 03 41` and `81 01 42`, i.e. a row count record and a name record that share the tag `81`.

**Parser:** `ReadColumnDesignation` reads a leading `81` child as the row count when its payload is one to four bytes
long, and requires the name record at the next position. It throws an `InvalidDataException` if the record at that
position holds none of the five tags or a payload length other than 1 or 2, or if the last payload byte is not a
printable character. `ApplyColumnDesignations` uses a positive row count for the column's `EndRow`. The rule holds for all
695 designations of the corpus without a single exception.

---

## Five separator runs close the designations of a sheet

**Where:** directly behind the last column designation of a sheet (see the section above). This is the break criterion
that tells whether another sheet of the same worksheet follows.

**Shape:** behind the last designation stand exactly five runs of

```text
00 00 00 00 00 0A
```

30 bytes in all. Their number does not depend on the number of columns of the sheet nor on the number of sheets of the
window. The byte run that follows them is what decides the further course:

```text
00  80 <len> 03 00 00 5E ...   another sheet follows: its description
00 00 00 00 00 00 0A           the last sheet: behind the terminator stand 66 bytes that describe
                               the preview image of the window, and behind them the image itself
```

Since the tag of a record is never `00`, a `00` at that position can only be padding, which makes the two cases
unambiguous. The byte count of the description of an additional sheet is a variable length integer - the additional
sheets of the `NumberOfSheets` variations use the two byte form `80 AB 01` - while the description of the first sheet of
a window in the corpus always uses the one byte form.

**Verification:** the parser verifies the tail for every sheet it walks, which are the 233 sheets of the 221 projects of
the corpus it accepts. The continuation branch is exercised by the four variations
`SysVariations/NumberOfSheets/OneBookOneSheetTwoColumns_{1MoreSheet,2MoreSheets,3MoreSheets}.opju`, which hold two, three
and four sheets and therefore six continuations. The distance from the terminator to the preview image is 66 or 67 bytes
in every project of the corpus.

**Sheets without columns are the exception.** A sheet whose description announces no column is not followed by the five
separator runs but by the undecoded structure `09 5F 53 45 50 44`, the ASCII text `_SEPD`, so the run of sheets is not
continued there.

**Parser:** `SkipSheetSeparatorRuns` verifies the five runs and returns the offset of the next sheet description, or -1
when the sheet is closed by the terminator; `ReadWindowArea` loops over the sheets of a worksheet until it gets -1. It
throws an `InvalidDataException` if a separator run is missing, if the run behind the five separators is neither the
`00 80` of another sheet nor the terminator, or if the description of the next sheet does not have the shape described
in the section "Sheet name marker of a sheet without columns".

---

## A text/numeric column is announced by the element width ten

**Where:** the element width record of the dataset description (see the section "The dataset description tells a
worksheet column from a matrix sheet") together with the descriptor of the column designation.

**Shape:** the element width of a text/numeric column is `0x0A`, stored as `85 01 0A` or - when the width is written as
a two byte value - as `85 02 0A 14`. No other dataset type of the corpus uses that width, so the width alone decides the
type of the items. The base type byte of such a column varies with the format history of the column: the corpus holds
the base types `0x20`, `0x21` and `0x30`, always together with the sub type `0x61`. The descriptor of the column
designation is the one byte `88 01 09`, or - for a populated YErr column - the nine byte payload
`09 00 03 00 00 03 00 30 61`.

**The block announces the capacity of the column, not the filled rows.** A text/numeric value block announces as many
items as the column can hold, and it carries no marker of the populated extent: the rows behind the last filled row are
stored as blank runs. The populated extent therefore is the number of rows up to and including the last row that holds a
value.

**Parser:** `ClassifyItemType` maps any base type with the element width `0x0A` to `ValueBlockItemType.TextNumeric`, and
`DecodeValueBlock` trims the trailing blank values of such a block so that the decoded values end with the populated
extent while the record keeps the announced item count. Numbers are stored inline; strings reference the pool behind
the block, as described below.

---

## Text/numeric row references and compressed string pools

**Evidence:** the dataset sections of `TwoWorksheets.opju`, `WksDifferentColumnTypes.opju`,
`WksDifferentDiagramAssoc.opju`, `WksDifferentNumericColumns.opju`, and `WksThreeGroups.opju`, compared with the
systematic `TextNumericContent` variations and the old `OriginOpjuParser` decoding rules. The systematic variations
alone did not expose standalone string references or reference runs containing blanks.

**Row encoding:** `00 00 <compact double>` is one number, and `01 00 <reference>` is one string reference. A zero
reference is an empty cell. `FF FF <row count varint> <kind>` introduces a group: kind zero contains numeric runs;
kind one contains string-reference runs. Both use the usual varint run control: even `c` repeats one stored reference
`c / 2` times; odd `c` stores `c / 2 + 1` individual references. This is a count of **rows**, not unique pool strings.
For example, the block at `0x72F` in `WksThreeGroups.opju` contains `05 01 07 00`: three literal references to
`Hallo`, `Ola`, and a blank. A following repeated zero reference fills the remaining rows. Nonzero references are
one-based **byte offsets**, not string ordinals.

**Pool framing:** the length-prefixed run behind an envelope of tag `95` names itself `_MSER_STRINGS_PSET`
(the actual bytes spell `MSER`, not `USER`). With offsets relative to the body behind its length byte:

| Offset | Meaning |
| ------ | ------- |
| `+0` | `01 23`, the 18 bytes `_MSER_STRINGS_PSET`, then `05 01` |
| `+22` | 16-bit little-endian property length, equal to body length minus 25 |
| `+24` | 32-bit little-endian decompressed byte count |
| `+28` | Raw LZ4 block, ending before the final zero byte of the body |

The decompressed block starts with `77 11 11 11 02 00 01 00 04 00 00 00`. Its word at `+12` remains uninterpreted.
The 32-bit little-endian words at `+16` and `+20` give the UTF-8 string-region byte length and string count.
The region starts at `+24`, contains that many NUL-terminated strings, and is followed by four zero bytes.
LZ4 matches can overlap, including matches inside strings; the encoded bytes therefore cannot be searched reliably
for the original strings. The earlier apparent header variants are consequences of LZ4 compression.

In `TwoWorksheets.opju`, the pool at `0x2D2` decompresses to 36 bytes containing `4,4` and `6,6`, addressed by 1 and 5.
Its column mixes a standalone string, the number 5.5, and a reference run containing the second string and blanks.
The first column of `WksDifferentNumericColumns.opju` demonstrates a pool with just one string, `Text`.

**Parser:** framing and decoding now walk reference runs consistently, retain internal blanks, and trim only trailing
blanks. `ReadStringPool` decompresses the pool and validates its lengths, header, string count, UTF-8, terminators,
and referenced string starts. Raw value blocks and pool records remain unchanged and separate from decoded values.
Dataset-section tests isolate this behavior from unrelated window-metadata failures; every `4.3683` fixture's dataset
section is exercised, alongside explicit mixed-value and malformed-pool regressions.
