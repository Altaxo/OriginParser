# Findings

Running log of properties that have been figured out while implementing the Origin `.opju`
reader. Each entry describes the observed byte patterns, where they occur and how the parser
recognizes them.

---

## Additional project variations

The additional, untracked 4.3683 projects expose forms not represented by the systematic fixture corpus:

- In `OneEmptyWorksheet_OneFunction.opju`, `AF` is a single-byte TLV tag. At `0x2BF0`, `0x2E36`, `0x306E` and
  `0x32A9`, the sequence `AF 02 80 3F` is one record with tag `AF`, length `02` and payload `80 3F`, followed by
  ordinary TLV records. It is not an unknown `AF 02` region followed by a parent beginning at `80 3F`. The parser
  recognizes `AF` in the general `0x80`–`0xAF` tag range.
- A text/numeric dataset width can be `85 03 0A 00 10` or `85 03 0A 00 30`. These forms are not
  unsigned integer widths; the meaning of the final byte is unresolved. The dataset name then uses
  the same three-byte-width tag convention as in the original corpus.
- `CB 11` occurs immediately after the names `Book1_E`, `Book1_F` and `Book1_G`, and `CB 10` after
  `Book2_C`, in worksheet dataset sections. The additional flags are unresolved; these datasets are
  associated with worksheets by their names and corresponding worksheet windows.
- Graph window descriptions can have markers `Column`, `Line`, `LINE`, `Scatter` or `SCATTER` instead
  of `ORIGIN`; some descriptions combine a `LINESYMB` or `LineSymb` template and settings in one child.
  A further observed graph child embeds `LINESYMB` behind other settings. Worksheet application markers
  can use `Origin` or an observed combined `ORIGIN-Te` and settings payload. Two descriptions have a
  13-byte settings record immediately after their 16-byte dates record; it is not a second dates record.
- A window date record with one 8-byte Origin timestamp (`86 08`) proves creation time but not modification time.
  The parser leaves the absent modification timestamp unresolved rather than deriving it from an adjacent record.
- A graph or worksheet window can follow an empty text block with a separate UTF-8 long-name block that has no CRLF
  comment separator. In `FB8D9EE6...`, the block at `0x11F01` gives workbook `V12T31303050S` its long name.
  The parser accepts this NUL-terminated block when it contains text and no control characters.
- In `8414C563...`, tag-`88` designation payloads `41 41` and `41 42` name columns `AA` and `AB`;
  both bytes are printable name characters, not a role byte followed by a one-character name.
- The graph at `0x5116` in `67BB…` combines its short name `Woehler_Torsion_TM_calc` and opaque
  metadata in the same counted field, separated by a NUL. Its separate UTF-8 long name contains
  spaces (`Wöhler Torsion TM calc`). The two `Daten` projects use a combined tag-`82` `DROPLINE`
  graph marker, followed later by tag-`85` dates and an adjacent tag-`85` settings record.
- In `6F047251…`, the unknown graph-area span at `0x4B1` begins with `A6 00` (consistent with an empty
  TLV), followed by `0A 00` of unresolved meaning. At `0x4B5`, `ED 01` is the base-128 byte count 237:
  the body occupies `[0x4B7, 0x5A4)`, and its closing `0A` is at `0x5A4`. The next parent candidate
  therefore starts at `0x5A5` without searching through the body. The same `A6 00 0A 00` prefix and
  counted-block boundary were checked in three other projects, with body lengths 238, 236 and 227.
  The body begins `01 0B SYSTEM` and also contains the names `AxesDlgSettings`, `_SEPD` and
  `_cart_object`. Two candidate compressed properties independently decode as raw LZ4: `AxesDlgSettings`
  has 102 bytes starting at `0x4E5`, consisting of a little-endian decoded length 198 and 98 LZ4 bytes;
  `_cart_object` has 57 bytes starting at `0x56A`, consisting of decoded length 85 and 53 LZ4 bytes.
  The first decodes to NUL-terminated XML containing `OriginStorage` and `UseSameOptions`; the second
  decodes to binary data. The tracked `OneGraph.opju` has the same prefix at `0x293` followed by a
  107-byte body and closing `0A` at `0x303`. In 365 additional projects, `A6 00 0A 00` occurred 3283
  times, while `A6 00 A0 00` did not occur. Those raw occurrence counts include arbitrary binary data.
  The repeated prefix alone does not establish whether it is a four-byte marker or an empty TLV followed
  by a separator.  The parser retains the four bytes together as `GraphPropertyBlockPrefixRecord` and
  frames the following `VariableLengthPrefixedRecord` only after a candidate parent with the observed
  `03 00 00 1F` subheader and a complete block beginning `01`. The internal property headers and the
  purpose of the prefix remain unresolved; the framing of the graph area tail around the block is
  described in the next entry.
- The tail of a graph window area is read in the regular pass. Behind the area's length-delimited
  blocks stands a candidate parent with the `03 00 00 1F` subheader (the graph-area parent), the
  `A6 00 0A 00` graph property block prefix and its counted body, then an unknown region, a
  page-section TLV run introduced by `A9 00`, and the descriptors of the graph's axes. Each axis is a
  parent record whose children hold the two-character axis label in a `80 02` TLV (`YR`, `XT`, `YL` in
  `E65A25A5...`) plus `A6 01` and `94 01 FF`; behind it stand `92 00`, a second parent record with the
  axis properties (subheader `05 00 00 84 03 16`), a `85` TLV and the `0A 00 00 00` separator.
  `ReadGraphAreaTail` frames this tail with the same heuristics that fill the gaps between the records,
  so its records are no longer marked as filled.
- A worksheet column designation can begin with `82 01 04` before the `81 02 03 41` name record;
  its four-row count and role/name agree with the corresponding dataset. The empty metadata marker
  can also be `82 01 08` rather than `84 01 08`.
- A window-area block can have a multi-byte length prefix beginning in the TLV-tag range. For example,
  a script block starts with `99 16`. Worksheet and matrix sheet descriptions are distinguished using
  the sheet subheader, rather than treating every byte in the tag range as a record start.
- A dataset type header can also be a tag-`84` record whose payload holds two unresolved bytes in front of the base
  type, the sub type and the `03` separator, e.g. `84 06 01 00 21 61 03 26` at `0x358` of `67BB…` together with the
  width record `80 01 16`. The parser recognizes this header form and, for this example, classifies the 38-row block as
  text/numeric. Other trailing bytes after the separator remain unresolved.
- A tag-`81` dataset type header can likewise include unresolved bytes before its base/sub-type/`03` sequence. In
  `C0BEB84F…` at `0x1185`, the payload is `10 00 00 17 00 21 61 03 E4 1B`; the parser locates `21 61 03` and
  classifies the following width-4 value block as text/numeric, while leaving the surrounding bytes unresolved.
- In `EA535C71…`, the string pool of `Book1_F@2` contains per-cell formulas such as `=D1/E1`. On sheet 2, the
  referenced cells are empty and the described result is empty; on sheet 5, the same expression refers to numeric
  cells and the described result is their quotient. The parser evaluates same-sheet arithmetic expressions with cell
  references, standard operator precedence, exponentiation and the observed base-10 `log()` function; formula text
  remains in the raw string-pool record.
- `2A71DFC9…` describes two `VR02` sheets in the order of identifiers 8 and 1. Its datasets `VR02_A@8` through
  `VR02_Q@8` belong to the first described sheet, and unsuffixed datasets belong to the second; the dataset suffix is
  an identifier, not the display position. Other identifiers not named by a sheet description remain unresolved.

The `Spitzenwerte` worksheet's `0A 00 8C ...` extension is an embedded `_SEPD` object, not a
sparkline theme. Both use a length-prefixed block after the shortened sheet-name trailer.

**Additional worksheet framing:** In the `Spitzenwerte` sheet the `8C 9A 01` length is 19724 bytes,
and its payload begins `01 09 _SEPD`; the block and its closing `0A` are retained without decoding.
Column metadata may use a variable-length byte count: `9A D5 01` announces 213 bytes. Designation
headers can also be `08 10 01 00 00 ordinal 00 flag xx` or `01 10 80 04 ordinal 00 flag xx`, where
`xx` is unresolved. A non-printable one-byte row count can have tag `80`. Metadata-free long-name
fields with tags `A0` or `A2` can carry explicit NUL-terminated text rather than an absent text field.
Two `Daten` worksheets use a 42-byte page trailer ending `FF FF 27 50`, followed by thirteen zero
bytes and `0A`. The 16 column designations use flag `01`. Short names can span several bytes or end
at a NUL before additional metadata. The designations are in display order, not dataset order:
`Daten_C` appears fourth in `67BB…` even though its dataset follows `Daten_B13`.

**Legacy column-name bytes:** In `BFC3929D…`, the dataset name records at `0x44B` and `0x4AE`
store `WL_570perlwei` and `WL_680perlwei`, each followed by `DF` within the counted name.
The `91 0B` fields at `0x1759` and `0x1704` also include `DF`. In Windows-1252 and ISO-8859-1,
`DF` encodes `ß`; `BF` encodes `¿`. This is consistent with the original names ending in `weiß`,
but the shared mapping does not identify a specific code page. The `83 0A` fields at `0x1E0D`
and `0x1EFA` contain only `570perlwei` and `680perlwei`, consistent with the short name Origin displays.
The parser preserves both forms, matching the name without the final `DF` only after exact matches.

This file also uses `C8/C9 50` for worksheet datasets with `book_column` names. The `WL` window has
an application prefix `04 00 03 00` normally seen on matrices, but the worksheet datasets and the
`03 00 00 5E` sheet subheader identify it as a worksheet. Its tag-`90` sheet identifier is directly
followed by `89 01 12` (18 columns). The 13-byte tag-`85` child at `0xF0D` is settings, not a second
timestamp. The designation at `0x1915` splits `Biegespannungsampl` at the metadata terminator:
`BF 82 07` introduces the remaining `ngsampl`, which is followed by four `BF` bytes. An `80 01`
row count can be printable (e.g. `78` at `0x1D1A`); the following `83` declares the name.

**Compressed worksheet page:** The `_LGS2` parent can be followed by `A9 00`, an `80 12` TLV
(18 payload bytes), then `81`, a base-128 uncompressed byte count, a base-128 compressed byte count,
that many raw LZ4 bytes, and three zero bytes. In `67BB…`, `A9` is at `0xB46`; `BB 0B` gives 1467
uncompressed bytes and `92 08` gives 1042 compressed bytes. The LZ4 bytes are `[0xB61, 0xF73)`;
after padding, the next parent (`__WIOTN`) is at `0xF76`. Its declared `0x46` length yields an
end at `0xFBD`; `92 00`, another `80 12` TLV, the 42-byte trailer, and its 14-byte separator
then lead to the first column parent at `0x100B`. The parser emits the continuation parent, both
TLVs, the `PageTrailer`, and its separator as separate records. In `CB4D…` the corresponding counts are 1590
and 1120, and the designation starts at `0xFF8`. Both compressed spans were independently walked
as raw LZ4 to verify their output counts. The parser preserves the data in a
`WorksheetLayoutSettingsRecord` without decompressing it.

Independent decompression shows the respective sheet names at payload offset `0x3F` and shared labels
`Origin Text`, `HotSpot Header`, `Picture`, and `EMBEDDING`. Both payloads also contain `Grid`,
`Current Cell.`, and several border-style labels, starting at `0x3AE`. This points to worksheet
layout and presentation settings, with possible object or editor configuration. The labels alone
do not establish which options are active or whether any actual embedded object data is present.

Each designation's parent is followed by one unresolved byte and three variable-length-prefixed records.
In `67BB…`, the suffixes at `0x1046`, `0x109C`, and `0x1519` start with `81`, `81`, and `9A`.
The first record can be empty, the second contains the nested long-name/unit/comment text, and the
third is empty in both projects. Empty records have no `0A` delimiter. At `0x1522` in `67BB…`,
five `00 00 00 00 00 0A` runs and `00 00 00 00 00 00 0A` close the sheet's designations;
these bytes precede the preview and are not the window-section terminator.

**Alternate formula framing:** Some additional worksheets use letter-keyed formula entries with `A7 01 08`
and `94 01 FF 92 00 00`, or with an adjacent `80 13 11` length-prefixed text run. The parser recognizes these
bounded forms and does not retain a text run as a formula unless its declared run is terminated in the sheet page.
**Other framing:** Some projects place named entries between the window-section terminator and the note
header. Observed names include `vv`, `ERR`, `findex`, `IMGEXP`, `AXISTYPE`, and `PAGE_NOCLICK`, each followed by `0A`,
eight bytes, and `0A`. The parser preserves a bounded complete run as unknown bytes when the normal note
header follows; the values' meaning is unresolved. In `67BB…`, the header is at `0x1190D` despite there being
no note windows. It is followed by a compressed `ResultsLog` at `0x11915` and the root project tree at `0x11B8D`.
A text/numeric string pool can also occur behind an observed `SYSTEM` prefix; its original record remains
intact while the pool is decoded. A standalone
text/numeric row can be `00 00 65`, denoting one blank, including when later rows have values. Note-name
records can also use tag `B5`, followed by the same length-prefixed name and note text framing.

---

## Worksheet formulas and sparkline themes

**Formula datasets:** comparing `ColumnFormula\OneBookOneSheetTwoColumns.opju` with the two formula
variants shows the affected column's dataset descriptor changing from `CA 10` to `CA 11`. Its designation
changes its trailing empty-metadata marker from `82 01 08` to `82 02 08 01` and uses an empty field
beginning `99 00`. The sheet page area contains the column name and the expression in a separate structure;
for example, the A variation contains `91 01 41 A7 01 28 AA 00 80 0B 09 B*B*(B-4)`. In the observed
entry a `03 00 00 06` header names the column, followed by `AA 00` and an `80` record whose length
includes a variable-length text byte count, the UTF-8 expression and a trailing tag. The designation marker
identifies the formula-bearing column; the parser associates the matching entry within the same sheet and
exposes the expression through `SpreadColumn.Formula` and the existing `Command` member. The surrounding
page area remains preserved as raw bytes. Stored calculated values remain
decoded normally; in the B variation the first value is **-29.5**.

An additional 4.3683 project uses the letter-keyed formula framing `91 01 41 A7 01 28 AA 00 00`
followed by a four-byte little-endian UTF-8 length and `0A` before `Col("Ch 1 Zähler")/2`. The parser
recognizes this alternate framing alongside the `94 01 FF 92 00 00` letter-keyed form.

An additional 4.3683 project contains formula entries for columns E, F and G with expressions `log(B)`,
`log(C)` and `log(D)`, respectively, and their designation records all carry `82 02 08 01`. Their page-area
entries start `80 26 03 00 00 06 8D C3 48 0B B8 BF ...`, rather than the systematic fixtures' fixed
`80 2A 03 00 00 06 8D 11 85 EB 51 B8 1E 85 BB BF ...`. In these entries the name record occurs four
bytes earlier relative to the entry start, while the subsequent `A7 01 28 AA 00` and formula framing match
the fixtures. The parser recognizes both observed header forms, checks the common name and formula framing,
and associates each expression with its marked column. The meaning and general framing of the differing
bytes have not been established.

A different 4.3683 project has a column E entry beginning at file offset `11AD` with the `8D C3` header and
containing `91 01 45 A7 01 28 AA 00 80 05 03 31 32 30 8E 00 00 00 00 0A`: the expression is `120`,
matching the adjacent Origin description. Its column E designation ends in `82 01 08`, not the previously
observed formula marker `82 02 08 01`. The parser now searches for the fully framed column entry even when
that marker is absent, in both the raw and decompressed sheet page; a marked column with no entry is still an
error. The marker's absence does not establish why Origin stores this formula differently.

**Sparkline themes:** making the sparkline row visible without a graphic retains the ordinary sheet-name
trailer. With a graphic in A, B or both, the name is followed by `0A 00`, then a base-128 length-prefixed
block whose payload begins `01 23 XFTHEME_SPARKLINES` and whose terminator is `0A`. The payload lengths
are 5254, 5253 and 5592 bytes respectively. The normal worksheet page area follows immediately. The
block's contents and individual sparkline settings are not decoded. The parser bounds and retains the
complete block as a `VariableLengthPrefixedRecord` for every worksheet sheet and rejects invalid length or
terminator. The additional project's `8C ...` prefix instead introduces the `_SEPD` object described above.

The theme payload can itself contain a named window description. In the A variant, the description named
`sparkline` begins at `0xAC5` with `80 87 01 0B 00 00`, inside the theme spanning `0x419` to `0x18A2`
(exclusive). It is not another top-level window. Window-area records must be followed by their declared
lengths before looking for another window in the unresolved tail; matching a window header inside these
counted blocks incorrectly truncates the enclosing worksheet area.

---

## Worksheet dataset descriptor (dataset header)

**Where:** in the child records of a dataset parent, directly after the dataset-name record and
before the value-block envelope. The parent also carries the element-width record and, depending on
its width encoding, an optional name marker.

**Shape:** the dataset descriptor has a payload of two to five bytes. In the systematic corpus its first
byte is `0xC8`, `0xCA` or `0xE8`; its second byte identifies the dataset kind: `0x10` or `0x11` for a
worksheet column and `0x50` or `0x51` for a matrix dataset. Additional files also have the first bytes
`0xC9` and `0xCB`, and descriptors such as `C9 10 30 CA` or `C8 10 1E 10 07`. The descriptor's TLV tag
does not determine that role; the parser uses its position after the dataset name and validates the
payload shape and kind.

Dataset names in the systematic fixtures are UTF-8. An additional project contains the invalid UTF-8
byte `DF` in names ending in `perlwei DF`; its encoding is not established, so the parser currently
rejects it rather than guessing. A worksheet name has the form `book_column` or `book_column@sheet`
(for example `Book1_A@2`); a matrix dataset name identifies the matrix. The element-width record in
front of the name is not recognized by its tag - the tags `0x85`, `0x80`, `0x81` and `0x83` occur -
but by its position: it is the child record in front of the name record, or in front of the name marker
when the name record has the tag `0x82`.

**Parser and tests:** `ReadDatasetDescription` locates the width record, the optional marker, the name
and the descriptor with `FindDatasetRecords`, and validates them in that order. `ParseDataSetToDOM` and
the dataset-section tests verify the resulting
worksheet/matrix ownership, including sheet suffixes and rejection of unknown dataset kinds; see
"The dataset description tells a worksheet column from a matrix sheet" for the complete observed
record layout.

---

## Column value type in the worksheet column designation region

Column designations are read from the worksheet window area, after the sheet description and page
section. Their framing and headers are described in "The designations of the columns of a sheet
follow the page section of that sheet"; they are independent of the dataset parent that stores the
column values.

The descriptor record determines the displayed value type and, where recognized, its format. A
one- or two-byte `0x88` payload carries a type code (`1` Text, `2` Time, `3` Date, `4` Month,
`5` Day, `9` TextNumeric) and optionally its format byte. Nine-byte `0x88` descriptors are accepted
only for the recognized extended TextNumeric, Date, Binary and Color forms. Other descriptor shapes
are rejected. Numeric designations can also carry a recognized numeric format code in a one- or
two-byte `0x88` payload.

**Parser and tests:** `ReadColumnDesignation` finds the descriptor among the designation's child
records, then `ReadColumnValueType` maps its type and format. The parser reads exactly the column
count announced by the sheet, and applies the metadata to the matching book columns; an invalid
designation fails parsing rather than silently dropping metadata. The format-specific fixtures and
tests are described below.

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

The designation tags `8D`, `8F`, `8A` and `8B` are currently treated as Numeric without a format
specification. Numeric columns can also use one- or two-byte `88` payloads whose first byte is a
numeric format code: `10` (Scientific), `20` (Engineering), `30` (DecimalWithMarks), `40`
(Scientific) or `50` (UserDefined). A nine-byte `88` descriptor with type code `0E` or `0F` is
recognized as Binary or Color. The `WksDifferentNumericFormattings` fixture verifies the numeric
mappings; unrecognized codes still throw.

Two constrained extended descriptors occur in worksheet designations. The populated TextNumeric
form is nine bytes and has the observed parameter shape
`09 00 {03|13} 00 00 {03|0B|14} 00 30 61`. The extended Date form starts `03 09`, has the observed
parameter shape `03 09 {03|13} 00 00 1D 00 10 60`, and represents Date with specification `0x0309`.
These are explicitly recognized shapes, not a general acceptance of arbitrary nine-byte descriptors.

For Numeric, TextNumeric, Binary and Color columns without one of these recognized forms, the
specification remains unresolved and keeps its default `Numeric_Decimal`.

**Parser and tests:** `ReadColumnValueType` derives the type and optional specification from the
designation descriptor. `ApplyColumnDesignations` assigns the specification only when the parser
recognized it; unresolved numeric formats therefore retain the column model's default. The time
specification values `0x020B` through `0x0211` are represented in `ValueTypeSpecification` and are
covered by the systematic time-format fixtures.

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

**Parser:** `ReadColumnLongName` reads this field immediately after the designation content. It
uses the metadata length to locate the text and its terminators, decodes the long name, unit and
comment, and leaves the metadata block itself uninterpreted. The `Custom1` time-format text remains
unexposed by the current column model.

---

## Object-pointer reference tokens in the column long name

**Where:** the text of a worksheet column's long name field can hold an Origin object-pointer
reference token instead of literal text. In `4.3683\0F3361F5C4...opju`, column 13 (short name `M`)
of sheet 2 stores the long name `?$OP:A=1` rather than the resolved text `rms radius, peak number 1`.
The same file also carries other reference forms: `?$OP:P=1X1`, `?$OP:R=1X1` and `?$OP:G=1`.

**The `__LONGNAME` string table:** the resolved text lives in a string table introduced by a PARENT
record whose third child is the TLV marker `91 0A 5F 5F 4C 4F 4E 47 4E 41 4D 45` (`91` tag, `0A`
length, the ASCII name `__LONGNAME`). In the fixture the marker sits at `0x105C5` inside a PARENT at
`0x105B0` (`80 23`, subheader `03 00 00 06`, children `9D`, `81`, `91 "__LONGNAME"`, `9E`). Behind
the marker a TLV `9E 01 28` record is followed by an unknown region that holds the strings:

```
AA 00 00 3F 00 00 00 0A                       <8-byte header, framing not fully confirmed>
"Lineare Anpassung of A26-0245_RgM B" 22      <string 0, terminated by 0x22 ('"')>
"rms radius, peak number 1" 22                <string 1, terminated by 0x22 ('"')>
00 0A 00 00 00 00 0A                          <terminator>
```

The reference `?$OP:A=<index>` selects the 0-based index into these `"`-separated strings, so
`?$OP:A=1` resolves to `rms radius, peak number 1`. The XML description mirrors the pairing as
`Label="?$OP:A=1" EscTransl="rms radius, peak number 1"`. The exact header length and the meaning of
the `9E` record are not yet proven.

**Parser:** `ReadColumnLongName` now carries a **temporary** resolution. When the decoded long name
starts with `?$OP:`, the helper `TryResolveObjectPointerReference` searches backward in the raw data
for the nearest `__LONGNAME` marker, skips the `9E` TLV and the 8-byte header, splits the region at
each `"` byte and returns the string at the requested index. Only the `?$OP:A=<index>` form is
resolved; the other reference types are left as raw tokens. This is a stopgap that does not decode the
`__LONGNAME` PARENT into the object model and should be replaced once the table framing is confirmed.

---

## Column width

The display width is stored in a `0x8D` record inside the column designation, immediately before
the six `0xBF` bytes that close its metadata. Its one- or two-byte payload is a little-endian
integer in tenths of a column unit. The nearby formatting records are separate metadata and do not
change this width encoding.

**Parser and tests:** `ReadColumnDesignation` recognizes the terminal `0x8D` record, reads its
payload as the width, and stores the value as `Widthx10`; the column model exposes the scaled
width. Column-width systematic fixtures and the mixed-layout regression test cover these forms.

---

## Time column values

Time values are stored as day fractions, like all numeric column values, in the block introduced by
the `9B 18` / `9D 18` envelope. The envelope payload holds the block length as a little-endian 64 bit
value at payload offset 8; the block itself starts with `0A 05`, followed by a varint row count and a
varint run control.

The run control encodes the number of values (`control / 2` for an even control,
`control / 2 + 1` for an odd one). An odd control introduces a literal run, which for doubles is
encoded with the `0x0C` predictor marker and decoded by `DecodeDoubleItems`. A `0x65` marker within
a repeated-double run denotes an empty value.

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

## A TLV tag is a context-dependent record-variant code, not a property or a content type

**Where:** the child `TLV` records inside parent records (dataset descriptions, sheet descriptions and window
descriptions) and the top-level `TLV` records of the file. Tags generally occupy the `0x80`–`0xAF` range (48
codes), with a few two-byte-tag forms (`0xC0`–`0xC3`) and note/results-log tags (`0x93`, `0x96`, `0xB5`) that
fall outside it.

**The tag does not name a property and does not name a content type.** The same logical role is carried by
different tags in different datasets and format versions, and the same tag is reused for different roles in
different schemas:

- The dataset-name record is tagged `0x82`, `0x95`, `0x96` or `0x97` (and `0x81`/`0x8C` where column properties
  are packed); the type header by `0x81`/`0x86` (base+sub) or `0x82`/`0x87` (sub-type only); the element-width
  record by `0x85` in the corpus but `0x80`, `0x81` or `0x83` in other projects; the preview-image pointer by
  `0x81` in `4.3683` and `0x84` in `4.3380`; the window long-name field by `0x99`, `0x9A` or `0xA2`; the note
  name by `0x93`, `0x96` or `0xB5`.
- Tag `0x81` alone holds preview-marker text, one-byte counts, four-byte type descriptors, eight-byte image-table
  pointers and the graph `ORIGIN` marker; tag `0x83` is the worksheet/matrix application marker, a dataset child
  and a window child; tag `0x80` occurs almost everywhere. A tag therefore cannot identify the content it holds.

**What the tag does encode is a record variant scoped to its schema and version.** Some variants pack structural
information about the record or its neighbours:

- The dataset-name tag announces the width encoding of the width record in front of it: `0x97` for a one-byte
  width, `0x96` for a two-byte width and `0x95` for a three-byte width. Where a marker record (`0x91`, `0x90`,
  `0x8F` or `0x92`) stands in front instead, the name takes tag `0x82` and the marker carries the announcement.
  In the corpus the name record is tagged `0x82` 298 times, `0x97` 266 times, `0x96` 32 times and `0x95` 10 times
  (see "The dataset description tells a worksheet column from a matrix sheet").
- The type-header tag selects the descriptor form: `0x81`/`0x86` carry base and sub type in a payload of at least
  four bytes whose third byte is `0x03`, while `0x82`/`0x87` carry the sub type only in a three-byte payload whose
  second byte is `0x03`.

**Why the tags look erratic:** the TLV tag space is small and fixed and has been stretched across format versions,
so codes are reused across roles and re-scoped between versions. The same logical slot is realized by different
variants depending on the dataset's width encoding, value type and version, so two datasets in one file can
legitimately use different tags for the same role. Nothing in the format promises tag stability; the tags are
internal writer/reader codes, not a self-describing schema. Property storage is positional and contextual rather
than tag-driven — for example the display column width is not in the dataset description at all but in a `0x8D`
record inside the column designation (see "Column width").

**Parser and tests:** the parser never resolves a record by its tag alone. `FindDatasetRecords` locates the width
record, the optional marker, the name and the descriptor by position and payload shape, using the name record's tag
only to announce the width length (`0x97`→1, `0x96`→2, `0x95`→3 bytes); `ReadWindowKind` reads the application
marker from the children; the column-designation and page-section readers key on position and separator runs. The
dataset-description, window and designation tests verify the observed record layout across the `SysVariations`
corpus and the paired `4.3380`/`4.3683` fixtures.

---

## Parent records (unnamed records that contain child records)

**Where:** dataset descriptions, sheet descriptions and window descriptions contain child records.
A dataset parent stands immediately before its value-block envelope; a sheet description stands
inside the bounded area of a worksheet or matrix window. For example, the dataset parent at `0xE5`
in `SysVariations/ColumnComment/OneBookOneSheetFiveColumns_A_B_C_D_E.opju` begins with `80 33`.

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

The parent payload begins after its encoded length and remains bounded by the declared size. Its
children are parsed within that boundary. Where a child run does not consume the whole payload, the
remaining bytes are retained as an unknown region when the caller permits an opaque tail.

**Parser and tests:** `ReadParentTLVRecord` and `ParentRecord.ReadParts` parse bounded nested
records at positions specified by the project structure; there is no candidate scan, flattening or
resynchronization pass. Dataset, sheet and window records retain their children within the parent, and
record-boundary tests verify that parsed top-level records preserve the file partition.

---

## Window description records (records that contain child records)

**Where:** one record per top-level window. In `SysVariations/NumberOfWindows/OneEmptyWorksheet.opju`
the worksheet window `Biro` starts at `0xEC` with `80 76`, i.e. tag `0x80` and length `0x76` (118).

A window description is the named form of a parent record: its content starts with the window-name
field instead of an ordinary sub-header, followed by child records and a closing tail. The reader
uses the declared parent boundary to keep those children and the tail together.

**Shape:** the payload is a name field, a run of child `TLV` records and a short trailing area:

```
80 76 | 06 00 00 42 69 72 6F | 92 0C ... 81 08 ... | C1 FF 05 3C 03 00 00 11 80 01 FC ...
^  ^    ^  --  --  --- name ---  -- 8 child records --  ^ trailing area, starts with a
|  |    |  |     |                                        non-TLV byte
|  |    |  |     +-- the name bytes (4 = field length - 2)
|  |    |  +-------- two zero bytes
|  |    +---------- field length, counting its own two zero bytes
|  +--------------- payload length 0x76
+------------------ tag 0x80..0x9F
```

The `NumberOfWindows` fixture folder contains worksheet, matrix and graph descriptions. Their
child records are nested within each window description, and the declared sizes vary with the window
name.

**Parser and tests:** `ReadWindowSection` reads descriptions at their expected positions and uses
the indexed preview images to delimit each following window area. Child records are available through
`WindowRecord.Children`, not as top-level entries of `Records`. Tests verify the observed name fields,
children, closing tails and associations with preview images.

**Window types:** `ReadWindowKind` determines worksheets and matrices from application markers and graphs
from template markers. In `OneEmptyWorksheet_OneLayout.opju`, `Layout1` starts at `0x22AB` and its
`81 06 LAYOUT` child identifies a layout; the preview table indexes its PNG at `0x2B11`. Its first
text block is empty and the next contains its long name and comment. Notes use the separate note-section
grammar and are not `WindowRecord`s. The project tree associates modeled windows and notes with folders.

The `Function1` window in `OneEmptyWorksheet_OneFunction.opju` is a graph, not the loose dataset `F1`.
The dataset descriptor includes `B1 60 03` and width `0B`; its value block at `0x12B` has one item,
the eleven bytes `2+7*sin(x)\0`. The observed width bounds the formula, which remains in the raw record
list rather than being assigned to a worksheet. Further function encodings and widths are not established.

In `OneEmptyWorksheet_OneFigure.opju`, the `Fig10` window description starts at `0x22AB`, after the
worksheet preview. Its `8E` text field at `0x2312` holds the long name and comment; a following counted
`SYSTEM` block repeats the original filename and path. Its `__OMEDIA` object is described by the parent
at `0x248E`. The `81` page at `0x24E3` contains the varint decoded length `0x856B`, varint compressed
length `0x83B3`, and an LZ4 block ending at `0xA89D`. Within the decoded media object, nested little-endian
lengths at `0x84` and `0x90` bound a PNG at decoded offset `0xC8` through `0x8535`. Its IHDR gives
685 × 460 pixels, and its IDAT stream decompresses to 1,260,860 scanline bytes. Origin re-encodes this PNG;
it is not byte-identical to the source file despite having the same dimensions. The compressed page is
followed by separators, two groups of length-framed records, and six terminal records. The image table indexes
only the worksheet preview, not the image window. `Image.GetImageStream()` exposes the decoded image separately
from the optional preview. In this fixture the terminal records are six `80 08` TLVs whose payloads contain seven
`BF` bytes and end in `B6`. In `OneEmptyWorksheet_OneFigure_OneGraph.opju`, the corresponding records at
`0xAAE5` through `0xAB3F` are six `80 0D` TLVs whose payloads are `01 11 82 01 01`, seven `BF` bytes and `AF`.
The parser accepts both exact forms as plain TLVs, using their declared lengths rather than the parent-record
length rule. In the combined fixture, two seven-byte `00 00 00 00 00 0A 00` separator runs at `0xAB3F` and
`0xAB46` stand between `Fig10` and `Graph1`; the window-section terminator follows the graph preview at `0xC5D9`.
The image table contains previews for the worksheet and graph, but not for `Fig10`. The media-header shape has
only been verified for the figure-only fixture.

---

## Long name and comment of a window

**Where and shape:** the window description ends with a closing record such as
`8B 04 FF 7F 00 00`. The following window area begins with length-prefixed records; in the `Biro`
fixture, the text record contains `Ächt\r\nThis is the first window, a worksheet\0`. An additional
4.3683 graph project has an empty first block `00`, followed by `08 Graph5 0A 00 0A`; the latter
holds the NUL-terminated long name `Graph5`.

**Parser:** `ReadWindowArea` consumes the framed records within the preview-image boundary. It reads
 the first record as the text block, or checks the next record for a NUL-terminated text value when the
 first is empty, then splits the value at the first CRLF into the window long name and comment and applies
 both to the matching worksheet book, matrix or graph. The rest of the length-prefixed window records
 remain represented in the record list.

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

The tree is read from its known position after the notes and results-log entries, including when a
project has no preview images. In `NumberOfWindows\OneNote.opju` the marker record ends at `0x53` and
the tree block starts at `0x21F` with the native length 279; in `TwoNotes.opju` it starts at `0x31F`
with the native length 427. Both files hold only notes windows.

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

The explicit ordinals identify windows in file order, not the order in which worksheet books were
created in the DOM. Notes entries have no explicit ordinal; their positions are inferred from the
remaining window ordinals and the recognized notes windows. `BookMetadataRegressionTests` mutates a
fixture so folder entries refer to window ordinals in a different order than book order, and verifies
that the resulting folder paths still attach to the intended books.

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

**Parser and tests:** `ReadProjectTree` frames the tree, and `ApplyProjectTree` parses the root and
nested folder entries, maps each supported file-entry value to a window ordinal or notes folder, and
checks that the explicit ordinals account for all described windows while the remaining ordinals
match the notes entries. Unknown file-entry forms are rejected. The regression test that swaps folder
entry ordinals verifies that paths follow window order rather than book creation order. Parsed folder
paths are exposed in `Folders`, including for projects without windows.

---

## Notes windows use a different description

**Where:** a notes window description does not carry its name in a name field. In
`NumberOfWindows\OneNote.opju` the description of `Lenja` starts at `0xFB` with `80 3F` (length 63) and
its payload begins `01 1A 80 01 1A` rather than a window-name field, so it is handled by the
separate notes-entry grammar rather than as a `WindowRecord`. The name is carried by the record
`93 06 "Lenja\0"` at `0x13B`, whose tag byte is the last byte inside the declared length of the
description.

**Shape:** behind the name record follows `0A <length> <text> 00 0A`, where the length counts the text
bytes and the terminating NUL. The text holds the long name, the comment and the content of the note:
`Kassel\r\nThis is the note window L_e_n_j_a\nThis is content inside the notes window:\r\nHere a second
line.`. Long name and comment are separated by `\r\n` as in every other window type; the content starts
behind a line feed that is *not* preceded by a carriage return. The name record tag is `0x93` in three
fixtures and `0x96` in `OneEmptyWorksheet_OneMatrixOneWorksheetOneNote.opju`.

**Metadata vs. note text:** the text of a notes entry contains a head only when it has a lone line feed between the
comment and the note content. That lone line feed is not a carriage-return/line-feed pair. The long name and comment in
front of it are separated by `\r\n`. Notes whose text consists only of content - for example text with CRLF paragraph
breaks and no lone line feed - have no metadata head; their long name and comment are empty and all text is retained
as the note content. This is a content-format distinction, not a distinction based on the note name or text wording.

**Parser:** `ReadNoteOrFolderSection` identifies note entries by the leading `0x01` payload byte and stops at the
results-log description, whose payload begins with `0x9D`. `ReadNoteEntry` uses the declared description length to locate
the name-tag byte (`0x93` or `0x96`), then reads the length-prefixed name and text and validates the closing block. The
record holding the modification date can vary between fixtures, so it is not used to determine note-entry boundaries.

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

**Parser:** `ReadNoteOrFolderSection` reads each notes entry as part of the note-section grammar and
creates its `NoteRecord`; `AddNoteToDOM` separates the note text from the window long name and
comment. The project-tree pass assigns the note's folder. A note has no `WindowRecord` description.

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

**Parser and tests:** `ReadWindowKind` matches the application marker in the nested child records:
worksheet and matrix markers have tag `0x83` with their respective four-byte prefixes, while a graph
marker has tag `0x81` and the `ORIGIN` payload. It rejects a missing, duplicate or unrecognized
marker rather than inferring the window type from its name or first child.

---

## Matrix windows and the name of a matrix sheet

**Corpus association:** each matrix window's name matches a matrix dataset name. A matrix dataset has a name record
followed by the matrix type marker `90 02 CA 50` or `CA 51`; the name record tag is `0x95`, `0x96` or `0x97`.
The `0x96` form occurs twice in the corpus, both times for the matrix `Aachen` of the `NumberOfWindows` fixtures.

**Shape of a matrix sheet description:** the sheet of the three `NumberOfWindows` matrices ends with

```
81 01 06 | 90 08 <8 bytes> | 89 01 25 | 80 01 F7 | C0 FF 8E 04 FF 01 00 04 A4 09 <name> 0A 00 10 01
```

which resembles the worksheet sheet-with-columns signature, with the ordinal marker `84 01 07`
replaced by `81 01 06` and the `88 08 <8 bytes>` record replaced by `90 08 <8 bytes>`. The name
block framing is identical. The signature occurs three times in the corpus,
in the three matrix fixtures of `NumberOfWindows`, and always names the sheet `Maßricht`; the value `25`
behind `89 01` is not interpreted. The matrix sheets of the other matrix fixtures (`MBook1`, `MReal`,
...) are not described this way — their names are only visible through the `94 FF FF 01 00` sheet-name
signature — so a matrix window without such a sheet description keeps an empty sheet list.

**Parser:** `ReadWindowArea` reads the matrix sheet description, name and coordinate properties
within the image-bounded area. `ApplyMatrixSheetName` uses the sheet's declared column count and the
matrix dataset item count to populate the sheet; matrix windows are modeled as `Matrix` objects, not
worksheet `Book`s.

---

## The preview image table pointer can be null

**Where:** the payload of the `PrvwOPJU` record, behind the eight marker bytes.

**Shape:** the marker record is `81 0A` followed by `PrvwOPJU` and an 8-byte little-endian offset of the
preview image table, so its declared length `0x0A` is six bytes short of the 16-byte payload. In `OneNote.opju`,
`TwoNotes.opju` and the five variations of `SysVariations\NumberOfFolders` those eight bytes are all zero: the project
contains no preview image at all, therefore it has neither an image table nor a single `89 50 4E 47` PNG signature
anywhere. Those files hold only notes or folder windows, which matches the observation that every fixture with a
preview image contains at least one worksheet, matrix or graph window.

**Parser and tests:** `ReadImageTable` treats a zero pointer as an absent table and returns no images;
nonzero pointers are validated against the table and image bounds. The regression test for projects
without preview images verifies that the pointer is zero and that neither PNG nor image-table records
are produced.

---

## Text column value blocks

A text value block stores the `0x0A` introducer, kind byte, item count and one length-prefixed UTF-8
string per row. Each string length must be below `0x80`; empty strings have length zero. The block
boundary is established in the same way as other value blocks: by the envelope's byte count when
present, and by walking the declared items when their encoding is self-terminating. The variable-
length-prefixed record and spacer after the block are separate records and are not part of its text
items.

**Parser and tests:** `WalkValueBlockItems` frames text rows and `DecodeTextItems` validates and
decodes the strings. Dataset-section tests parse all fixtures, and the text-content variations check
the decoded values.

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
the envelope. The envelopes of text columns and of single precision columns hold a filler instead; these blocks are
bounded by walking their self-terminating item encodings.

**Parser:** `ReadDataColumn` reads the parent description, envelope and block in sequence. The
24-byte envelope's eight-byte field at payload offset 8 gives the block byte count, or the filler
`0x2222222222222222` indicates that no count is stored. The block begins with `0x0A`; its kind,
item count and values are then validated by `ReadValueBlock`. When the envelope provides a count,
the parser also walks supported item encodings and rejects a mismatch. When no count is present,
only a self-terminating item encoding can establish the boundary; otherwise parsing fails rather
than guessing. The value-block record includes the `0x0A` introducer, and the following
length-prefixed record and spacer are read separately.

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
cell values of the TextNumeric column (`Müller`, `Meier`, `Schultze`, `Lampe`) are stored. The parser now decodes and
validates the length-prefixed pool, including its compressed form, before resolving TextNumeric references.

**Not every envelope states a count:** 68 further records of the same shape hold the filler
`22 22 22 22 22 22 22 22` in the count field instead of a length (51 of tag `0x9B`, 17 of tag `0x9D`), so the
blocks of those datasets cannot be bounded this way. The section two further down shows how their end is
computed from the items instead.

**The eight bytes behind the count** are a function of the block: for blocks shorter than eight bytes they are
the block content repeated cyclically to eight bytes (192 of the 196 cases with a count below 8), for longer
blocks they look like a checksum over it (for example `92 7E 6A DC F9 B2 8E 80`). Their meaning is still
unknown.

**Parser:** `ReadDataColumn` reads the 24-byte envelope at the known position after each dataset
parent, and `ReadRunBehindValueBlock` handles the tag-specific record that follows the block. Tag
`0x95` carries the TextNumeric string pool; its length-prefixed body is passed to the pool decoder.
The pool is decompressed and validated before text references in the value block are decoded (see
"Text/numeric row references and compressed string pools").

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

**The type of the items comes from the parent description in front of the envelope.** The element width record
announces how many bytes an element occupies, the width being one of `01`, `02`, `04`, `08`, `0x0A`, `0x10`,
`0x32`. It is the child record in front of the dataset name record, or in front of the name marker, because its
tag is not fixed and its payload can hold further properties in front of the width bytes; see the section "The
dataset description tells a worksheet column from a matrix sheet". In front of the width record
stands the type header: a record of tag `0x81` or `0x86` with at least four payload bytes whose third is `03`
announces the base type in the first and the sub type in the second payload byte, while a record of tag `0x82`
or `0x87` with three payload bytes whose second is `03` announces the sub type only and leaves the base type
open. The mapping is: width `8` with base `0x01` or `0x10` and sub type `0x40`..`0x6F`, or with no base type
and sub type `0x50` or `0x60`, is a Double; (`0x03`, `0x04`) is Single; (`0x01`, `0x10`) is a complex number;
(`0x01`, `0x04`), (`0x03`, `0x02`) and (`0x21`, `0x01`) are the signed or unsigned integers of width 4, 2 and 1.
The text bases `0x20`, `0x21` and `0x30` are not told apart by their width, because the width of a text column is the
text capacity the user chooses for the column and is not a fixed value: the low nibble of the sub type separates the
two text families, `1` marking a text/numeric column and `0` a text column, while the high nibble only records the
format history of the column. The width `0x0A` of the fixture corpus is therefore a sufficient, but not a necessary
marker of a text/numeric column; see the section "A text/numeric column is announced by the element width ten".
The rule covers the corpus well: every one of the 787 parent records in front of an envelope of the corpus, and every
one of the 594 of the additional projects, has a width record. The four blocks whose element width was not recognized -
all in the two projects with the `Daten_A` anomaly described in the section "The dataset description tells a worksheet
column from a matrix sheet" - are classified by the sub type rule now; datasets of the additional projects whose type
header the parser does not recognize yet keep their encoded block undecoded.

**What is behind the block** is one variable-length-prefixed record followed by a three-byte zero spacer, and only
that framing is required: a byte count, that many bytes and the closing `0A` (a count of zero is the single byte `00`
and carries no `0A`). The content of the record is not assumed, because it differs between projects and not only with
the tag of the envelope. In the tracked corpus the content happens to be fixed per envelope tag, which is how the
walking rules were checked for the blocks without a stated length: behind a block of tag `0x9B` always comes the
four-byte record `02 01 00 0A` (length 2, content `01 00`), and behind blocks of tag `0x9D` and the single block of
tag `0x8B` comes the one-byte empty record `00`. All 563 blocks of those three tags follow this pattern. At the end of
a data column section the spacer is followed by the terminator `00 00 00 00 00 0A 00` described in the next section;
otherwise it is followed by the next column, with any additional zero padding before it.

**The record holds named property sets.** The corpus content `01 00` and the content seen in the additional Origin
2026 projects (folder `4.3683`, not part of the tracked corpus) - `01 0B "SYSTEM" 03 00 8E 02 01`,
`01 25 "_SERIES_OBJECT_MORE" 05 01 ...`, and in one project a `_MSER_STRINGS_PSET` set nested inside the properties of
a `SYSTEM` set - are named sets. Each name is preceded by a variable-length byte count that covers the name and the
properties of the set (`0B` = 11 for `SYSTEM`, `23` = 35 for `_MSER_STRINGS_PSET`, `25` = 37 for
`_SERIES_OBJECT_MORE`), and one record can hold several sets, in either order. Those projects also use the envelope
tags `0x96`, `0x9A`, `0x8F` and `0x90`, which the corpus does not show; the record behind the tag `0x96` is the
ordinary `02 01 00 0A`. The framing of the sets themselves is not resolved and their content stays uninterpreted in
the record list.

**The string pool announces itself by its name.** The value block of a text/numeric column references the strings of
the column by offsets into the pool, so the pool has to be handed to the decoder before the values are decoded. It is
recognized by the introducer `01 23 _MSER_STRINGS_PSET` at the start of the record content and not by the envelope tag
`0x95`, which the corpus alone suggested. In the systematic `TextNumericContent` variations, every column with only
numeric values has a block of tag `0x9B` followed by `02 01 00 0A`, while the variations containing strings have a
block of tag `0x95` followed by the length-prefixed string pool; that correspondence holds for those variations only.
The pool nested inside a `SYSTEM` set is not decoded yet, because `ReadStringPool` requires the pool to fill the whole
record body (open issue).

**Verification:** walking the items reproduces the end announced by the envelope wherever both are available.
Reading every data column of the corpus (see the next section) yields 607 value blocks, 509 of them bounded by
the count of their envelope and 98 bounded by their items alone: 44 Text, 26 Single and 28 integer blocks. All
509 walked blocks agree with their envelope, and every one of the 98 blocks without a stated length ends exactly
where the fixed region behind it begins. `SysVariations/DeserializedDataType/OneBookOneSheetThreeNumericColumns_Int32_Double_Double.opju`
shows the whole chain: the parent description at `0xE5`, the envelope of tag `0x9B` at `0x116` with the filler in
its count field, the block `0A 05 27 4E 00` from `0x130` to `0x135` - 39 items, one run of 39 equal values, the
value stored as the single byte `00` - and the region `02 01 00 0A` from `0x135` on.

**Parser:** `ReadValueBlock` reads the `0x0A` introducer, kind byte and item count. `GetItemDescriptor` determines the
item type from the dataset parent, and `WalkValueBlockItems` frames self-terminating Text, TextNumeric, Single, Double
and integer items. `ParseDataSetToDOM` decodes values while creating the column, using the associated string pool for
TextNumeric references. When the envelope states a length and the walk agrees, the block is bounded by both; when they
disagree an `InvalidDataException` is thrown. Complex numbers and datasets with an unreadable descriptor do not reveal
their block end, so an envelope without a length for those encodings causes a `NotSupportedException` rather than a guess.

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

**Padding and runs:** in the corpus the run behind a block is `02 01 00 0A` behind an envelope of tag `0x9B`, `00 00`
behind tag `0x9D` and behind the single envelope of tag `0x8B`, and the length prefixed string pool of the sheet
behind tag `0x95`; the additional Origin 2026 projects hold named property sets here instead, as described in the
previous section. The padding behind that run is three bytes for tags `0x9B` and `0x95` and two bytes for tags `0x9D`
and `0x8B`, both in front of the next column and in front of the terminator. The three zero bytes the parser requires
directly behind the run were seen in every additional project examined as well.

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

**Parser:** `ReadDataColumnSection` reads columns sequentially until it reaches the shared window-section
header. For each column, `ReadDataColumn` reads the parent, envelope, value block and the length-prefixed run behind
the block. `ReadRunBehindValueBlock` validates only the framing of that run and its three-byte spacer, and returns
the run as the string pool when the run names itself `_MSER_STRINGS_PSET`. Padding is retained in the record list,
and the section terminator is represented by a `WindowSectionHeaderRecord`.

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

## The preview images are thumbnails of the window content

**What they show:** every preview image is a small rendered thumbnail of the window it closes, not a picture of the
data itself. The images are RGB (`colorType` 2, 8 bit per channel) and small - about 200 pixels wide and 150 to 200
pixels tall - so they are window previews rather than full-resolution exports.

**Worksheet and matrix windows** show the spreadsheet grid of the sheet: column headers along the top, row separators
as horizontal rules, a vertical column divider, and the cell values drawn inside the cells. An empty worksheet still
shows the empty grid with its headers; a worksheet or matrix with data shows the populated cells. The matrix preview
is the same grid view over the matrix rows and columns.

**Graph windows** show the plotted graph: a mostly white canvas with the plotted curve or line drawn in the plotting
area. A graph without plotted data is a nearly blank canvas with only the axis frame.

**Verification:** the previews were extracted from the fixture corpus with the image table and inspected pixel by
pixel. `OneWorksheet.opju`, `TwoWorksheets.opju` and the `NumberOfWindows` worksheet fixtures render as a spreadsheet
grid; `Matrix137x179.opju` and the matrix fixtures render as a matrix grid; `OneGraph.opju` and the graph fixtures
render as a white plotting canvas with a curve. The image count matches the window count one-to-one, as the window
section already establishes.

---

## The window section follows the data column section

**Where:** at the first byte behind the data-column terminator. `ParseIntoRecords` recognizes that seven-byte
boundary marker as the header of the window section, then reads the window entries and their terminator without searching.

**Shape:** every window section has the same seven-byte marker at its start and end:

```text
WindowSection := Header WindowEntry* Terminator
Header        := 00 00 00 00 00 0A 00
Terminator    := 00 00 00 00 00 0A 00
```

The header is shared with the data-column section: it is the data-column terminator, and the first window (if any)
follows it directly. With no described windows, the same header is followed immediately by the window terminator. The
terminator is also present in projects whose windows are only folders or notes, because those have no ordinary window
description.

**Corpus check:** all 247 project files have exactly one `WindowSectionHeaderRecord` and one
`WindowSectionTerminatorRecord` with the marker bytes above. In projects with described windows, the header ends exactly
at the first window description; in the seven projects without them, it ends exactly at the section terminator. The five
folder-only projects and `OneNote.opju`/`TwoNotes.opju` are the empty-window examples.

**Framing of a description:** the tag is `0x80` in all 226 descriptions, and their declared lengths are `0x73` (19
times), `0x76` (16), `0x77` (157), `0x79` (4), `0x7A` (4), `0x7E` (2) and `0x7f` (24). The payload
is the name field `<field length> 00 00 <name>` - the field length counts its own two zero bytes but *not* its length
byte, so the field spans `field length + 1` bytes - then the child records, then the trailing block. The name bytes are
printable ASCII in every description.

**The child run:** the descriptions hold 6, 7, 8 or 9 child records (8 in 223 of them). `WindowRecord.Read` parses
children within the description's declared boundary. `0xC0 0xFF` is retained as a two-byte opaque region; a non-tag
remainder, or a child that would extend beyond the boundary, is retained as an opaque tail. In
`OneWorksheetWithTwoSheets.opju` the `0x86` child is written without its length byte, so the first content byte is
mistaken for that length byte and the child reaches far beyond the boundary; it is framed by its known content length
instead (see the section about the window dates). The trailing block is 23..52 bytes long (25 bytes in
218 descriptions) and always closes with the record `<0x8B|0x9B> 04 FF 7F 00 00`, i.e. with the six closing bytes already
described in the section about the long name of a window.

**Every window is closed by its preview image:** no byte in front of a description announces the next one - neither the
description nor any record behind it holds an offset or a length that points further - so the image table is the only
landmark that leads on from one description to the next. A window entry and the section are

```text
WindowEntry := WindowDescription Content PreviewImage 0A
WindowSection := Header WindowEntry* Terminator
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
one byte behind that marker. After the last image of a project no further description appears; the image end marker is
followed by the seven-byte window terminator. The last image of a project always ends between `0xCD` and `0x3D0` bytes
in front of the image table, so the table always stands behind the terminator of the window section. The corpus-wide
section-marker test verifies the header and terminator records for all 247 projects.

**The area between a description and its image** contains length-prefixed window metadata and, for
worksheet or matrix windows, the sheet description and its metadata. The parser reads these blocks
within the boundary established by the corresponding preview image; worksheet page settings are
skipped, while sheet names, column designations, and supported window metadata are decoded.

**Parser and tests:** `ReadWindowSection` reads descriptions and their preview images in file order,
checks the image terminator and section terminator, and delegates the bounded intervening bytes to
`ReadWindowArea`. That reader applies the window long name/comment and reads worksheet or matrix
sheet metadata. Tests verify the window/image one-to-one order and section boundaries across the
fixture corpus.

## The note and folder section holds the notes, the results log entry and the project tree

**Chunked 7F TLV payload:** a TLV with tag and initial length byte `Tag 7F` can continue its payload without a tag
repeat. At `0x3112` in `OneEmptyWorksheet_OneLayout.opju`, `8F 7F` is followed by a 127-byte chunk, then continuation
length bytes `7F`, `7F`, and final length `56`, producing four payload chunks of 127, 127, 127 and 86 bytes. The
`ChunkedTLVRecord` exposes the concatenated payload, its chunk lengths and a `NextOffset` that includes the continuation
length bytes. It ends at `0x32EA`, where the next ordinary TLV begins.

**Exact `01 11` parent closing byte:** unnamed parent shapes with subheader `01 11` and declared length `N` are exact
when byte `payloadOffset + N - 1` is `A2`. The `A2` byte is the closing child of the parent, not a separate unknown region.
`ParentRecord.ReadParts` and `TryReadCandidateParent` both apply this rule, so the same graph/axis description parses
symmetrically in direct and fill framing (for example `A8D9` in `OneEmptyWorksheet_OneFigure` and `2EDA` in
`OneEmptyWorksheet_OneGraph`).

**Where:** at the first byte behind the window section. `ParseIntoRecords` calls `ReadNoteOrFolderSection` at the offset
behind the last record of the window section, so the section is entered without searching for it.

**Shape:** the section holds one entry per notes window, then the entry of the project in the results log, then its
terminator, then the project tree:

```text
NoteSection   := Header NoteEntry* ResultsLogEntry Terminator TreeBlock
Header        := 00 0A 00 00 00 00 0A 00
NoteEntry     := 80 <len> <payload[len]> <nameLen> <name> 00 <textLen> <text> 00 0A <block[63]>
                  payload[0] = 01, payload[len-1] = 93 | 96
ResultsLog    := 80 <len> <payload[len] = 9D ... B5> 0B "ResultsLog" 00 0A 01 00 0A
Terminator    := 00 00 00 00 00 00 0A 00
TreeBlock     := <u32 length> 0A 80 06 04 DE 36 10 03 89 <content>
```

All 247 projects of the corpus walk that grammar exactly, and every one of them holds exactly one results log entry and
exactly one project tree.

**File trailer header:** immediately behind the project tree, or behind the preview-image table when one is present, the
file holds a short header whose trailing bytes are `01 08`. It is a `FileTrailerHeaderRecord` with either 3 bytes (for
example `6A 01 08`) or 4 bytes (for example `D4 0D 01 08`). This header is distinct from the unknown-region gap and is
followed by the remaining trailer TLV records.

Only the four projects
`SysVariations/NumberOfWindows/{OneNote,TwoNotes,OneEmptyWorksheet_OneNote,OneEmptyWorksheet_OneMatrixOneWorksheetOneNote}.opju`
hold notes entries - five notes in total.

**The criterion for another notes entry:** as in the data column section a record tag is never `00`, so a `00` byte at
the place of a tag can only be the padding of the terminator that closes the section. A description whose payload starts
with `01` is a notes description, and the description of the entry in the results log is the only one of the section
whose payload starts with `9D`; that is what ends the run of notes entries without searching.

**The section header is the fixed eight-byte marker** `00 0A 00 00 00 00 0A 00`. It follows the window-section
terminator directly and ends immediately before the first notes entry or the results-log entry. In the record view it is
two `Separator000ARecord`s (`00 0A` and `00 00 00 00 0A`) followed by one zero filler byte. All 247 projects carry this
header and the eight-byte terminator below; the corpus-wide section-marker test checks both records and their adjacency.

**The declared length of a notes description is short by one byte:** the tag byte of the name record behind the
description is the last byte the declared length counts, exactly like the length byte of a parent record counts one
byte more than its payload. In `SysVariations/NumberOfWindows/OneNote.opju` the description at `0xFB` declares `0x3F`
bytes, its payload starts `01 1A 80 01 1A 80 06 ...` and ends with `... 92 50 93`, so the name record `93 06 "Lenja" 00
0A` starts at the last declared byte. The five notes of the corpus declare 61, 63, 63, 64 and 67 bytes. The tag of the
name record is `93` in four notes and `96` in one.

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
the text is empty in every project of the fixture corpus. This is the record the section about the window section already
reported as `80 13 9D 10 <GUID> <GUID> B5 0B "ResultsLog" 00 0A`.

In both external `Daten` projects, the description instead starts `80 16 98 01 01 81 10`, followed by
16 identifier bytes and `B5`. The usual counted `ResultsLog` name is followed by a 32-bit little-endian
body length and `0A`. The body starts with a 32-bit little-endian decoded length, followed by raw LZ4
and a `0A` delimiter outside the counted body. The decompressed text is NUL-terminated UTF-8.

**The terminator of the section** is eight bytes: six `00` bytes, a `0A` and a `00`. The parser emits it as a
`NoteSectionTerminatorRecord`; it is immediately behind the results-log entry.

**The project tree declares the folder hierarchy and associates file entries with windows.** Window,
worksheet-sheet and matrix-sheet names are read from their window descriptions and window areas; note
names are read from note entries. The tree supplies folder paths and file-entry ordinals, as described
in "Project tree: folder entries and their file entries". The block is introduced by a 32-bit
little-endian byte count, a `0A` byte and the marker `80 06 04 DE 36 10 03 89`. Like a parent
record's size field, the count includes the marker byte that follows the length field.

**Evidence for that framing:** in every project that holds an image table, the byte the byte count announces is exactly
the offset the pointer of the preview record announces for the table - 226 of the 247 projects of the corpus, all of
them without exception. The 21 projects without an image table are the projects whose windows are notes or folders
only; their tree ends inside the zero padding in front of the records that close the file, e.g. the tree of
`SysVariations/NumberOfFolders/NoFolder.opju` starts at `0x128`, declares `0x4D` bytes and ends at `0x176`, where the
records that close the file begin.

**Parser:** `ReadNoteOrFolderSection` reads the notes entries in sequence, then the results-log entry,
section terminator and length-bounded project tree. It validates their framing and required markers,
retaining notes and results-log entries as records and the tree as a `ProjectTreeRecord`. The section
records preserve the file's byte boundaries.

---

## The dataset description tells a worksheet column from a matrix sheet

**Where:** the child records of the parent record that stands in front of the 24 byte envelope of a value block. The run
of children that describes the dataset starts at the element width record and ends at the dataset descriptor, which is
the record the section "Worksheet dataset descriptor (dataset header)" describes.

**Shape:** the description is the run

```
<width record>            the element width as the last bytes of the payload
[ 91 | 90 | 8F  01 xx ]   an optional marker, one byte of payload
[ 82 | 97 | 96 | 95 ]     the name record, the name as UTF-8 text
<descriptor>              the dataset descriptor, 2 to 5 bytes of payload
[ 82 01 02 ]              occasionally a further record behind the descriptor
```

The name record anchors the run, because its tag announces the number of width bytes: one byte for `97`, two bytes
for `96` and three bytes for `95`. Where a marker stands, the name record always has the tag `82` and the marker
(`91`, `90` or `8F`, with one byte of payload) carries the announcement instead. The element width record is the child
record in front of the name record, or in front of the marker, and the width bytes are the last bytes of its payload:
the record can hold further properties in front of them.

**Evidence for that framing:** all 787 datasets of the 247 projects of the corpus and all 594 datasets of the additional
projects follow it, with the name record of the corpus tagged `82` 298 times, `97` 266 times, `96` 32 times and `95` 10
times. The marker payload is not limited to a small range - the values `01` to `09`, `0A`, `0B`, `0D`, `0F`, `11`, `13`,
`14`, `15`, `17`, `1C` and `1D` occur - so the marker is only framed by its tag and its one byte length, not by its value.

**The width record is recognized by its position, not by its tag.** In the corpus it is always the record of tag `0x85`
whose payload is exactly the width: one byte `01`, `02`, `04`, `08`, `0A`, `10` or `32`, two bytes `08` or `0A` followed
by `14` or `16`, or three bytes `01`, `02` or `04` followed by `00 08`. The additional projects use the tags `85`, `80`,
`81` and `83` for that record, and its payload is then longer than the width, e.g. `81 05 ... 0A` or `83 0D ... 0A 14 30`.
Besides the widths of the corpus, the three-byte text/numeric widths `0A 00 10`, `0A 00 20`, `0A 00 30`, `0A 14 10` and
`0A 14 30` occur; the two bytes behind a three-byte width are `00 08` for the unsigned integer types and `00 10`,
`00 20`, `00 30`, `14 10` or `14 30` for the text/numeric ones, and their meaning is not known. The float `1.0` stored
as `85 02 F0 3F` cannot be mistaken for a width record any more, because it does not stand in front of a name record.

**The kind of the dataset comes from the descriptor:** the second byte of its payload is `0x10` or `0x11` for a worksheet
column (592 datasets of the corpus) and `0x50` or `0x51` for the cells of a matrix sheet (15 datasets). The first byte is
`C8`, `C9`, `CA`, `CB` or `E8`, and the payload is two to five bytes long; the additional projects have descriptors such
as `C9 10 30 CA`, `C8 11 80 1C` and `C8 10 1E 10 07`. Other descriptor kinds remain rejected rather than guessed.

**Two projects hold width bytes that are no element width.** The dataset of the parent at `0xE5`, named `Daten_A`, and
the dataset of the parent at `0x1F1` of the identical projects
`67BB9EBD798E69421CF8383786EAA759EEB8D8C45F4AF90232A3F372A560874D.opju` and
`CB4DF62B1311314540D4EF0FD7FD8A8E4E1572D990A946420C5BB7F4650AE44B.opju` (at `0xE5` and `0x1EB` there) have the width
bytes `16` and `15 00 10`, although the value block of `Daten_A` (`0A 05 26 ... CE FA`) hand-decodes as a text/numeric
block of 38 rows. No child of that parent holds `0A`. The type header of that dataset is `81 04 21 41 03 26`, i.e. the
base type `0x21` and the sub type `0x41`, and the sub type marks a text/numeric column: the width byte `16` is the text
capacity of the column and not the `0x0A` of the fixture corpus, so the block is decoded as a text/numeric block of 38
items (see the section "A text/numeric column is announced by the element width ten").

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

**Parser:** `ReadDataColumn` reads the parent, obtains the item descriptor from its children through
`FindDatasetRecords`, bounds
the value block and reads any string pool before calling `ParseDataSetToDOM`. The parser creates a
worksheet `SpreadColumn` under the book and sheet from its dataset name, or a matrix dataset under
the named matrix and sheet. It preserves the encoded value-block bytes and metadata on the column and
also decodes cell values during parsing; complex columns retain separate real and imaginary values.
Invalid width, name or descriptor shapes are reported as data errors rather than silently skipped.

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
that are *Origin date values* - the same scale the values of date columns use (see "Date column values and precision"),
i.e. `2440587` is the value of the unix epoch and an integer value names midnight, half a day below the astronomical
Julian day number. In 253 descriptions the child is `86 10 <creation> <modification>`, in one description it is
`86 08 <creation>`, and the two graph windows hold the two doubles in a child `85 11 <one byte prefix> <creation>
<modification>`. An additional graph form uses tag `84`, payload length `0x12`, and prefix `01 80` before the two dates. In
the additional project `D8DEB27E068866511552616C58F0AA5FEBB164D31CF0A7A921144E47A34F311F.opju`, the record at `0x6321`
has this shape and decodes to the `Graph1` dates in its adjacent description. The first double is the creation date and
the second the modification date of the window; every window kind holds them, a worksheet, a matrix and a graph alike. A
few descriptions use a compact repeated-byte prefix, see below.

The fraction of the day is the time of day, so the seconds are stored even though the application shows the dates only
to the minute: the window `Book1` of `SysVariations/CreationDate/OneBookOneSheetTwoColumns.opju` holds
`2461381.7298495369`, which names `17:30:59` while the application shows `17:30`, and the variations of that folder
confirm the order of the two doubles - `OneBookOneSheetTwoColumns_MD.opju` changes only the second double, the others
change both. A double of this magnitude determines a value only to about ten microseconds, so the sub-second digits of a
decoded timestamp are usually noise, and most projects do store whole seconds. The stored value names no time zone - it is
the calendar time the application displays, i.e. the local time of the machine that wrote the project - so the parser
reports the timestamp with the zero offset. The decoded values are plausible editing timestamps, e.g. the window `Book1`
of `DateTimeColumns.opju` is created at `2460629.768831` and modified at `2460629.772199`.

**A dates child can use a repeated-byte prefix:** `86 C0 <byte> 0D <13 literal bytes>` expands to two doubles:
`C0 <byte>` represents three copies of `<byte>`, and `0D` counts the remaining thirteen literal bytes. In
`OneWorksheetWithTwoSheets.opju` (both versions), `C0 22 0D 41 E7 C5 42 41 ...` gives the creation bytes
`22 22 22 41 E7 C5 42 41`, or `2024-11-08 12:12:45`. In additional project `2A71DFC9...`, VR01 has
`C0 77 0D CF 4A C6 42 41 ...`, yielding `77 77 77 CF 4A C6 42 41`, or `2025-05-26 14:54:00`, matching
Origin's displayed time. The previous interpretation as two literal doubles incorrectly gave 12:11:49.635 and 14:49:21,
respectively. `RepeatedPrefixDatesRecord` preserves the encoded bytes and expands them before date conversion; recognition
also checks the record boundary and both decoded dates. The following modification timestamp remains unchanged.

**The remaining children are not interpreted:** the first child (`0x8F`..`0x95`, 12 or 15 bytes), the second
(`84 05` or `81 05`), the one behind the application marker (`81 0C`) and the last one (`81 08`) are the same in nearly
every description - `81 0C` holds the six 16 bit values `300, 70, 25600, 0, 600, 600` in 255 descriptions and
`3000, 70, 25600, 0, 600, 600` in the two graph windows - so they carry the default layout rather than per window
metadata. The long name and comment of a window do **not** stand inside the description: their block begins at the
first byte behind it (see "Long name and comment of a window") and is applied later by `ReadWindowArea`, not by
`ParseWindowRecordToDOM`.

**Parser:** `ParseWindowRecordToDOM` reads the kind of the window from its application marker and either creates the
object of the window - an empty `Book` for a worksheet without columns, a `Graph` for a graph window - or refines the
`Book` or `Matrix` created from its datasets, setting its name, creation and modification dates, and description record.
It throws an `InvalidDataException` if a description holds no application marker or holds it more than once, if the
marker has a shape other than the three above, or if the dates record has an invalid shape or value.

---

## The designations of the columns of a sheet follow the page section of that sheet

**Where:** the area of a worksheet window behind the description of one of its sheets (see the sections "The window
section follows the data column section" and "Sheet name marker of a sheet without columns"). The column value type
section above describes the designation metadata; here the complete sheet area is read in its sequential structure.

**Shape:** behind the name record of the sheet stands the page section of the worksheet. The parser skips this opaque
settings block, which in a page section that holds no compressed worksheet page is closed by the fixed 29 byte sequence

```text
FF AB 11 02 F7 01 0F 01 00 07 42 FF FF FF FF 0A 00 21 01 FF 01 00 2F 01 00 01 00 39 50
```

behind which follow thirteen zero bytes and a single `0A`. That sequence closes the 20 page sections of the corpus that
hold no compressed page: the 19 of the `4.3380` projects and the first worksheet of `TwoWorksheets.opju`.

A page section that holds a compressed worksheet page is not closed by that sequence. There the six leading bytes
`FF AB 11 02 F7 01` are the last bytes of the payload of the `81` record that stands in front of the trailer, and the
records behind the compressed page are ordinary TLV records: the run begins with the pair `92 00` and `80 12 <18 bytes>`,
and it ends at the first byte that is no tag of the `0x80` to `0xAF` range or whose length byte would reach into the
separator. The trailer is the remaining 23 byte sequence

```text
0F 01 00 07 42 FF FF FF FF 0A 00 21 01 FF 01 00 2F 01 00 01 00 39 50
```

Of the 288 page sections that hold a compressed page and a trailer, 287 end with that trailer and one
(`RepresentationOfNaN.opju`) with one byte more. The bytes between the compressed page and the `92 00 80 12` anchor are
framed by parent records and a trailing TLV run. In `E65A25A5...opju` they are a parent record whose `91` child holds the
string `SCT`, a trailing TLV run (`92 00`, `80 04`, four zero bytes and the `0A` separator), and a second parent record
whose `8F` child holds the string `__WIPR`; the regular parser reads these leading records instead of leaving them
uninterpreted.

The designations of the columns start behind the separator and follow one another without any gap, so the number of
columns the sheet description announces (see the section "Sheet name marker of a sheet without columns" for that count)
is the break criterion of the section. A designation is a parent record whose byte count counts one byte less than the
record really is: the byte behind the counted content is the tag of the long name field, which belongs to the
designation although it stands outside the byte count.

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

**The long name field** begins at the tag byte the byte count left out. That tag lies in the TLV tag range and is
observed as `9A`, `A2` and `99`, with `9A` by far the most common; the parser keeps it as a `LongNameFieldTagRecord`
because the field is framed by the variable length byte counts behind the tag and not by the single length byte of a TLV
record. Behind the tag comes the byte count of a metadata block - `00` for the default formats, in which case the record
`84 01 08` stands directly in front of the tag - then a single `0A`, the byte count of the text block, the byte count of
the text itself, the text with its terminating zero byte and the closing sequence `0A 00`. The text holds the long name,
the unit and the comment of the column, separated by a carriage return and a line feed. A text block length of `00`
means that the column carries none of the three texts.
One additional empty-field shape is `A2 00 00 00`; the parser accepts it only with the verified zero bytes following
the zero metadata length.

In the date-column comments of `DateTimeColumns.opju` and `WksDifferentColumnTypes.opju`, the text block contains the
three-byte sequence `C1 59 07` where the displayed comment has `YYYY`. The inner text length ends immediately before this
token, while the outer length still frames the complete text and its NUL terminator.

**Parser:** `ReadColumnDesignations` locates the page section trailer, verifies the thirteen zero bytes and the `0A`, and
reads exactly the announced number of designations. Behind a compressed page, `TryReadPageEndTLVRecords` walks the TLV run
that starts at the first `92 00 80 12` pair leaving at most 64 bytes up to the known end of the page section, emits every
framed record and takes the bytes from the first byte that breaks the framing as the trailer. The parent-framed records in
front of that run are read by `TryReadWorksheetPageEndLeadingRecords`, which reuses the unknown region filler's candidate
parent and trailing TLV run framing and leaves the span uninterpreted when it is not completely framed. `ReadColumnDesignation`
rejects a designation that does not start with `80`, that has a byte count below 9, that holds neither header form, that
has a flag other than the five above, or whose child records reach behind the content. `ReadColumnLongName` uses the
outer length to bound the complete field, accepts the observed `C1 59 07` date-format token in addition to ordinary
length-matched text, and rejects other inconsistent lengths or fields not closed by a zero byte and `0A 00`.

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
it stands directly behind the header or directly behind the row count record. Its tag is one of `80`, `81`, `82`, `83`,
`87` or `88`, and its payload is one byte holding the name of the column or two bytes holding the plot role in front of the
name. The large TextNumeric fixture has `80 02 03 41` for column A with plot role X. In the earlier corpus the two byte form occurs as `82 02` 261 times and as `87 02` 44 times, the one byte form as `83 01`
218 times, as `88 01` 170 times, as `81 02` once and as `81 01` once. The position decides, because tag and length alone
cannot tell the two records apart: `81 01 27` is the row count 39, while `81 01 42` is the name `B`.

An additional 4.3683 project has `82 01 04 82 01 42` in column B's designation (and the same name-record
shape for C through E). Origin describes all four as Y columns. Thus an unprefixed name record can use tag
`82`, and the default role 0 means Y regardless of its tag. This also agrees with the role-0 mapping in the
legacy OPJ parser. Explicit nonzero roles remain determined by the name payload, not the name tag.

**A name record longer than two bytes holds the name in one of three shapes.** The additional projects name their

columns beyond `Z`, and there the length of the record is simply the length of the name: the payload `42 31 30` of
`83 03` is the short name `B10` of the tenth column. Such a payload is unambiguous, because a row count never consists
of printable bytes alone. Two other longer shapes occur: the payload can announce the end of the name with a zero byte,
as `01 41 00 73` of `82 04` (the role 1, the name `A`, two unresolved bytes behind the terminator), and it can hold the
plot role in front of the name without any terminator, as `01 41 43` of `82 03` (the role 1 and the name `AC`). A role
byte is never printable while a name always is, so the first payload byte tells those two shapes apart.

**Verification against the fixtures:** the row counts are the row counts of the columns. The reference fixture of
`SysVariations/TextContent` announces 39 rows in its description text and holds `81 01 27`, the fixture
`OneBookOneSheetTwoTextColumns_300Rows.opju` holds `81 02 2C 01`, and `OneBookOneSheetTwoTextColumns_66000Rows.opju`
holds `81 03 D0 01 01`. Treating the row count as a name record is exactly what made the last two fixtures fail: their
name record is `81 02 03 41` and `81 01 42`, i.e. a row count record and a name record that share the tag `81`.

**Parser:** `ReadColumnDesignation` reads a leading `81` child as the row count when its payload is one to four bytes
long, and requires the name record at the next position. It throws an `InvalidDataException` if the record at that
position holds none of the six tags, or if a payload longer than two bytes is neither terminated by a zero byte behind a
printable name, nor role-prefixed, nor printable throughout. `ApplyColumnDesignations` uses a positive row count for the
column's `EndRow`. The rule holds for all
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

**Sheets without columns are the exception.** A sheet whose description announces no column is followed by the
length-prefixed `_SEPD` object. In 4.3683 it is then followed directly by the page parent: in
`OneEmptyWorksheet_OneGraph.opju` the parent at `0x32B` has subheader `03 00 00 23` and `_LGS2`, followed at `0x358`
by the length-delimited compressed worksheet page. The base-128 uncompressed length `94 0A` is `0x514`, the compressed
length `F9 06` is `0x379`, and three zero padding bytes lead to the next parent at `0x6EF`. The parser walks this page,
then its page-ending parent/TLV/trailer/separator records. The final preview-description bytes remain an opaque bounded
region before the PNG image at `0x88E`, but they are emitted in the regular pass rather than left as a fill-stage gap.
The run of sheets is not continued after a sheet without columns.

**Parser:** `SkipSheetSeparatorRuns` verifies the five runs and returns the offset of the next sheet description, or -1
when the sheet is closed by the terminator; `ReadWindowArea` loops over the sheets of a worksheet until it gets -1. It
throws an `InvalidDataException` if a separator run is missing, if the run behind the five separators is neither the
`00 80` of another sheet nor the terminator, or if the description of the next sheet does not have the shape described
in the section "Sheet name marker of a sheet without columns".

---

## A text/numeric column is announced by the element width ten

**Where:** the element width record of the dataset description (see the section "The dataset description tells a
worksheet column from a matrix sheet") together with the descriptor of the column designation.

**Shape:** the element width of a text/numeric column is `0x0A`, stored as `85 01 0A`, as `85 02 0A 14`, or - when the
width is written as a three byte value - with the suffix `0A 00 10`, `0A 00 20`, `0A 00 30`, `0A 14 10` or `0A 14 30`.
The additional projects store the same width in records of the tags `80`, `81` and `83` with further properties in front
of it, e.g. `81 05 ... 0A` or `83 0D ... 0A 14 30`. No other dataset type of the corpus uses that width, so the width alone decides the
type of the items. The base type byte of such a column varies with the format history of the column: the corpus holds
the base types `0x20`, `0x21` and `0x30`, always together with the sub type `0x61`. The descriptor of the column
designation is the one byte `88 01 09`, or - for a populated YErr column - the nine byte payload
`09 00 03 00 00 03 00 30 61`.

**The width is the text capacity, the sub type decides the family.** The additional projects hold text/numeric columns
whose element width is not `0x0A`: the two `Daten` projects store the width bytes `16` and `15 00 10` (22 and 21 bytes)
together with the type header `81 04 21 41 03 26`, i.e. the base type `0x21` and the sub type `0x41`. The width of a text
or text/numeric column is the text capacity the user chooses for the column, so it is bounded by nothing but the format.
What tells the two text families apart is the low nibble of the sub type: `1` is text/numeric, `0` is text, while the
high nibble only records the format history. The parser therefore maps any base of `0x20`, `0x21` or `0x30` whose sub
type ends in `1` to a text/numeric column, and a base `0x20` or `0x21` whose sub type ends in `0` and whose width
exceeds `0x0A` to a text column.

**The block announces the capacity of the column, not the filled rows.** A text/numeric value block announces as many
items as the column can hold, and it carries no marker of the populated extent: the rows behind the last filled row are
stored as blank runs. The populated extent therefore is the number of rows up to and including the last row that holds a
value.

**Parser:** `ClassifyItemType` maps any base type with the element width `0x0A`, and any text base whose sub type ends
in `1`, to `ValueBlockItemType.TextNumeric`, and
`DecodeValueBlock` trims the trailing blank values of such a block so that the decoded values end with the populated
extent while the record keeps the announced item count. Numbers are stored inline; strings either reference the pool
behind the block or are written into the block, as described in the next two sections.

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
`Hallo`, `Ola`, and a blank. A following repeated zero reference fills the remaining rows. References are variable-length
integers; nonzero references are one-based **byte offsets**, not string ordinals. Compact numeric marker `64` encodes zero.

**Pool framing:** the length-prefixed run of a text/numeric column names itself `_MSER_STRINGS_PSET`
(the actual bytes spell `MSER`, not `USER`). It can stand alone or follow another property set in the same
length-prefixed record. In `05C6B1…`, the block at `0x1D8` has a run at `0x1ED` beginning with
`01 2D _Storage_Cell_Ref_Data_ 05 01 36 00`. The first property's 54 opaque bytes run from `0x20C`
to `0x242` (exclusive), where `23 _MSER_STRINGS_PSET` begins. The leading `01` belongs to the set list,
so the parser supplies it to the existing pool decoder without changing the raw record. The older
observed `SYSTEM` prefix is also supported. The same project's `Daten_B@2` has a standalone pool at
`0x67A`; its nine strings decode in the expected order with blank rows at positions 4 and 9.

With offsets relative to a standalone pool body behind its length prefix:

| Offset | Meaning |
| ------ | ------- |
| `+0` | `01 23`, the 18 bytes `_MSER_STRINGS_PSET`, then `05 01` |
| `+22` | Variable-length property byte count, followed by a zero byte |
| after the length and zero | 32-bit little-endian decompressed byte count |
| after the decompressed byte count | Raw LZ4 block, ending before the final zero byte of the body |

The decompressed block starts with `77 11 11 11 02 00 01 00 04 00 00 00`. Its word at `+12` remains uninterpreted.
The 32-bit little-endian words at `+16` and `+20` give the UTF-8 string-region byte length and string count.
The region starts at `+24`, contains that many NUL-terminated strings, and is followed by four zero bytes.
LZ4 matches can overlap, including matches inside strings; the encoded bytes therefore cannot be searched reliably
for the original strings. The earlier apparent header variants are consequences of LZ4 compression.

In `TwoWorksheets.opju`, the pool at `0x2D2` decompresses to 36 bytes containing `4,4` and `6,6`, addressed by 1 and 5.
Its column mixes a standalone string, the number 5.5, and a reference run containing the second string and blanks.
The first column of `WksDifferentNumericColumns.opju` demonstrates a pool with just one string, `Text`.

**Large-file observations:** The pool in `OneBookOneSheetOneColumn_60000RowsAt39997.opju` has `B2 82 08 00`
at its property-length position: `B2 82 08` is the varint 131,378, followed by zero. The decoder uses this
length and successfully decompresses the pool, which contains 33,000 strings. In the value block, the 39,997
initial blank rows are followed by `00 00 64`, the first populated value, numeric zero. Standalone string references
use variable-length integers: for example `01 00 80 01` references byte offset 128. Framing and decoding support
variable-length references in standalone values and literal or repeated runs. The large-file test verifies all
60,000 populated values and the preceding blanks end to end.

**Parser:** framing and decoding now walk reference runs consistently, retain internal blanks, and trim only trailing
blanks. `ReadStringPool` decompresses the pool and validates its lengths, header, string count, UTF-8, terminators,
and referenced string starts. Raw value blocks and pool records remain unchanged and separate from decoded values.
Dataset-section tests isolate this behavior from unrelated window-metadata failures; every `4.3683` fixture's dataset
section is exercised, alongside explicit mixed-value and malformed-pool regressions.

---

## A text/numeric column without a string pool writes its strings into the value block

**Evidence:** the columns of `0F3361F5C4DB664B29DC31BD192B3D8C3288BFF44B641FFAAE5896C91A609754.opju` with the value
blocks at `0x4AD3` and `0x4C61`, and the column at `0x4365` of `05C6B1DE9D1E…3869.opju`.

**Shape:** the string items of a text/numeric column are references into the string pool behind the value block - unless
the column has no pool at all. A column without a pool cannot reference anything, so its string items hold the string
itself, framed exactly like the items of a text column: one length byte below `0x80` and the UTF-8 bytes behind it, the
length `0` being the blank. The framing of the runs does not change: `FF FF <rows> 01` introduces the string rows, an
even run control repeats one stored string `c / 2` times, an odd one stores `c / 2 + 1` strings, and `01 00 <string>` is
a standalone string row. The block at `0x4AD3` announces 19 items and holds:

```text
0A 05 13 FF FF 13 01 0F              19 rows of strings, eight different ones
18 "cell://Notes.Description"
15 "cell://Notes.UserName"
11 "cell://Notes.Time"
15 "cell://Notes.Equation"
1B "cell://Notes.AutoUpdateMode"
13 "cell://Notes.Weight"
21 "cell://Notes.SpecialInputHandling"
17 "cell://Notes.DataFilter"
16 00                                eleven equal strings, the stored one being the blank
CE FA
```

The second block of the same project at `0x4C61` mixes the forms: `FF FF 13 01 05 11 "cell://Input.C1.X" 00 00 20 00
CE FA` is three different strings - one of them `cell://Input.C1.X`, the other two the blank - followed by sixteen equal
blanks.

**The pool is the discriminator, not the cell-reference set.** The strings are the cell references of the column, and the
property set `_Storage_Cell_Ref_Data_` behind the block announces them, but that set alone does not decide: reading every
data column of the additional projects gives 431 text/numeric blocks whose trailer carries that set together with a
`_MSER_STRINGS_PSET` pool, and those columns keep their references. What decides is whether any of the four records
behind the block carries a pool, be it standalone or nested behind a `SYSTEM` or `_SERIES_OBJECT_MORE` prefix.

**The records behind the block are known before the block is walked.** The envelope announces the byte count of the
block, and that count covers everything behind the `0x0A` introducer including its `CE FA` terminator, so the offset of
the four records behind the block follows from the envelope alone. `ReadDataColumn` therefore reads those records first
when the length is stated and only then walks the items, and the walk of a block without a pool skips the length prefixed
strings instead of reading them as references. For the blocks whose envelope holds the filler, the walk has to deliver
the end of the block first and assumes the pool references, as before.

**Parser:** `ReadDataColumn` peeks the trailer records at the announced end and passes whether a pool was found as
`hasStringPool` into `ReadValueBlock` and `WalkValueBlockItems`; `ValueBlockRecord` stores the flag, so that the walker
and `DecodeTextNumericItems` decide the same way. `SkipInlineString` frames the string in the walk and
`ReadSpanInlineString` decodes it, rejecting invalid UTF-8. The trailer records are added to the record list after the
value block record, so the list stays ordered by offset.
`TestOriginOpjuColumnData.TextNumericWithoutStringPoolDecodesInlineStrings` covers the literal run, the repeated run and
the standalone row.

**A possible target of a cell reference:** In the same project, `A260245RgM_C@2` stores
`cell://Notes.Description` at `0x4ADC`, whereas Origin's description reports `Linearen Fit durchführen` for its first
row. The UTF-8 bytes for that text occur at `0x18E04` and `0x27D3D` inside two XML-like `OriginStorage` fragments,
each under `Calculation/Notes/Description`. The next two references, `Notes.UserName` and `Notes.Time`, also match the
corresponding neighboring XML values in the description, supporting the interpretation that the references address
analysis-tree values rather than a Notes window. The fragments lie within the currently unknown region beginning at
`0x18776`; control bytes are interspersed in the apparent XML. Their framing, decoding, ownership and the general
reference-resolution rules remain unresolved, and the parser still exposes the stored references.

---

## The page section of a sheet is introduced by a zero length record

**Where:** the area of a window behind the description of one of its sheets, in front of the column designations (see the
section "The designations of the columns of a sheet follow the page section of that sheet"). Where the window area code
does not read the page section itself - the page sections of matrix windows and the settings blocks between the page
elements of a window - the group is framed while the unrecognized gaps between the records are filled.

**Shape:** a page section begins with a zero length record, `92 00` in front of the page section of a worksheet and
`A9 00` in front of the page section of a matrix, followed by the settings record of that page section and closed by an
eight byte separator:

```text
92 00                     zero length record that introduces the group
80 <len> <content>        the settings record of the page section, observed lengths 03 to 12
00 00 00 00 0A 00 00 00   the separator that closes the group
```

The same pair introduces the record run behind a compressed worksheet page, where the parser framed it already; the
dumps of `OneBookOneSheetThreeNumericColumns_Double_Double_Double.opju` show both uses, the group at `0x807` and the pair
at `0x844`.

Behind the settings record stands the page section data. An `81` field can be followed by multi-byte variable integers
(`81 86 04`, `81 C2 0A`, `81 FE 0A` in the corpus), so framing it by its first length byte alone would swallow
the separator and the records behind it; the walk stops in front of such a record and the page section data stays
unrecognized. At least the graph block described below uses two lengths and raw LZ4 data, not an ordinary TLV.

One additional fixed prefix precedes a worksheet-page parent in 305 of the 4.3683 files: in
`OneEmptyWorksheet_OneGraph.opju` it begins at `0x772`. It is 26 bytes: the fixed 18-byte sequence
`81 8E 02 13 17 00 01 00 5F FF FF FF FF 00 01 00 E5 50`, followed by eight zero bytes. The following parent starts
at `0x78C` and has tag `80`, declared length `39`, subheader length `0A`, and proven content end `0x7C6`. The prefix
and parent are emitted from their declared boundaries; the first 26 bytes are retained as a
`WorksheetPagePrefixRecord`, while the parent itself retains its subheader and child/unknown regions.

**Corpus:** all 376 groups that the dumps left as a single unknown region are now framed, 420 of them introduced by
`92 00` and 38 by `A9 00`; the framing added 870 TLV records, 332 separators and 3 zero byte fillers. A zero length
record with another tag is not an anchor - the `88 00` inside the `__WIOTN` continuation of `Matrix71x29.opju` is
content, not a record.

**Parser:** `FillUpUnknownRegion` calls `TryReadPageSectionTLVRun` at every position of a gap that holds no candidate
parent. The run starts only at `92 00` or `A9 00` and reads records whose single length byte is below `0x80` and keeps
them inside the gap. It stops in front of a position that `TryReadCandidateParent` accepts, because a parent record is
the better interpretation of it: the `80 2B` record behind the `92 00` at `0x3B9` of `OneGraph.opju` is a parent record
with nine children, not a settings record. The zero bytes and `0A` markers behind the last framed record become a
`Separator000ARecord`, or a `ZeroBytesFillerRecord` when they hold no `0A`. `OriginOpjuUnknownRegionTests` covers the
group, both anchors, the yield to a candidate parent and the stop at a multi byte length. While adding those tests the
dump of a plain TLV record was corrected to label its continuation lines with the offset of the payload, which is two
behind the offset of the record.

### Graph settings block after `__BCO2`

In `6F04725169C722D36E84234E8521A105C1448E3EDFD92847C11EE637C8280B23.opju`, the record
following `92 00` at `0x85F` can be interpreted as a parent whose `80 11` at `0x861` counts exactly
17 content bytes: the eight-byte subheader `07 03 E7 00 1D 01 22 02`, then `8C 01 E7` and
`80 04 1D 01 00 00`. This interpretation ends at `0x874`. It differs from the usual unnamed-parent
convention, where the declared length counts one byte more than the content: that convention would end at
`0x873` in the middle of the second child. The same bytes occur in `OneGraph.opju` at `0x575` onward.
This supports a parent-like interpretation but does not independently establish its semantics.

At `0x874` the subsequent bytes match the existing compressed worksheet layout framing: `81` is followed
by the base-128 **uncompressed** length `A2 04` (546), then the base-128 **compressed** length `95 01`
(149) at `0x877`. The 149 bytes from `0x879` through `0x90D` are a raw LZ4 block which decodes to exactly
546 bytes. Three zeros at `0x90E` through `0x910` follow the block, and another parent begins at `0x911`.
The identical compressed block in `OneGraph.opju` decodes to the same length and is likewise followed by
three zeros. Thus `A2 04` is strongly supported as a length, not a two-byte tag. The `0x877` length and
block are not a `VariableLengthPrefixedRecord`: the byte immediately following the block is `00`, not its
required `0A` terminator. The contents of the decompressed graph settings remain unresolved.

The gap scanner retains `80 11` as an ordinary TLV because its parent interpretation is still provisional. After
`92 00` and a matching settings header it validates the two lengths, three padding bytes and LZ4 output length. It
then emits a `GraphCompressedSettingsRecord` beginning at `81`, preserving the encoded bytes and compressed payload,
and emits the three zero bytes separately as filler. Invalid or truncated candidates are not classified as compressed
settings; the contents and ownership remain unresolved.

---

## Unresolved graph child prefix `9E C0 51`

In `6F04725169C722D36E84234E8521A105C1448E3EDFD92847C11EE637C8280B23.opju`, the candidate parent
at `0x94A` has declared length `9D 01` (157) and ends at `0x9E9`. After its child `8E 01 0A` at
`0x9BC` comes `9E C0 51 01 01` at `0x9BF`. From `0x9C4`, ten ordinary single-byte-tag TLVs fit exactly
through the parent boundary at `0x9E9`: their tag/length pairs are `81 03`, `82 01`, `84 02`, `83 01`,
`86 01`, `8C 02`, `8F 02`, `83 02`, `83 02`, and `85 01`. The following `81 00` is outside that
candidate parent. The tracked `OneGraph.opju` has the same prefix at `0x741` and a corresponding child run.

One possible interpretation is an unresolved `9E` byte followed by the two-byte-tag TLV `C0 51 01 01`;
another is a three-byte tag `9E C0 51` with length `01` and payload `01`. In the 365 additional 4.3683
projects, a raw search found `C0 51 01 01 81 03` 898 times: the immediately preceding bytes were `9E`
(433), `B0` (160), `AB` (178), `9D` (116), or `AC` (11). These are raw matches, not independently
verified parent boundaries; their changing leading byte is compatible with either interpretation and does
not prove that `9E` is a separate record or that three-byte tags exist. The current candidate-parent scanner
leaves this prefix and the subsequent child run in an unknown region; no new parsing rule is inferred here.

**TODO:** Do not add a parser rule for this prefix yet. Preserve it as unresolved until analysis proves whether
`9E` is a separate prefix byte, whether `C0 51` is a two-byte tag, and whether the interpretation is stable
in graph and non-graph parents. The exact sequence has been seen in both tracked graph dumps:
`NumberOfWindows/OneGraph.dump` at `0x741` and
`NumberOfWindows/OneEmptyWorksheet_OneGraph.dump` at `0x28FA`.

## Exact-length parent variants

The length field of an unnamed parent normally counts one byte more than its content. Corpus evidence also exposes
specific exceptions. Window descriptions count content exactly; their closing `8B|9B 04 FF 7F 00 00` record is the
recognition proof. Three additional graph patterns are now bounded narrowly:

- Parents with subheader `01 11` are exact-length in the graph/axis region. In
  `OneEmptyWorksheet_OneGraph.dump`, for example, parent `0x2C0F` declares `0x39` and extends through `0x2C49`,
  consuming the closing `A2` byte. The next parent starts at `0x2C4A`. This repeated `A2` terminator occurs for all
  14 `01 11` parents in that dump.
- The graph-settings parent shape with subheader `07 03 ...` and tag `80 11` is exact-length. It has a complete
  eight-byte subheader followed by the TLV children; exact framing makes the block end before the following length,
  as described in the graph-settings section above.
- No-subheader parents with a first child tag `85` are not generally assumed exact. Ambiguous no-subheader parents,
  including `0x2885`, retain the ordinary unnamed-parent convention unless a separate shape proves otherwise. The region
  around `0x29F1` is ordinary TLVs after the graph-tail C0 FF loads, not a proven parent.
- A no-subheader parent is also exact when its exact end begins a complete variable-length-prefixed block followed
  by the known three-byte zero breaker. In `OneEmptyWorksheet_OneGraph.dump`, parent `0x281C` declares `0x1E` and
  ends exactly at `0x283C`, leaving `B1` inside the parent. At `0x283C` the block `0B 5C 6C 28 31 29 20 25 28 31 29 00 0A`
  is framed as a variable-length record, followed by `00 00 00` at `0x2849` and parent `0x284C`. This is a separate
  exact-length proof; it does not justify changing all no-subheader or `81`-starting parents.

These exceptions are intentionally shape-restricted. The parser does not change all `80` parent records to exact
length: ordinary unnamed parents, three-byte-subheader parents, and ambiguous `87`-prefixed parents keep the usual
one-byte-more convention.

**Worksheet page graph-settings parent at `0x7C8`:** the `80 12` parent with subheader `07 03 B8 08 DA 0A 80 02`
holds one complete child `8C 08 B8 08 00 00 DA 0A 00 00` and ends at `0x7DC`. The `81` at `0x7DC` is the first byte
after this exact parent; `80 05 3E 14 00 01 00` follows at `0x7DD`. The repeated block beginning `4C 03 00 01 00 01 00 48`
at `0x7E4` is now framed as a variable-length-prefixed record: `0x4C` announces 76 payload bytes, the payload runs
from `0x7E5` through `0x831`, and the closing `0A` is at `0x832`; the next offset is `0x833`. The page trailer starts
there and remains separate from the counted block.

**Parent-child implicit-anchor rule:** inside a proven ParentRecord, a single tag is implicit when it is immediately
followed by a valid C0-C3 two-byte TLV candidate. In `OneEmptyWorksheet_OneGraph.dump`, child `86` at `0x799` is implicit;
it is followed by `C3 33 03 DB 3F DE`, then `C2 DD 13 ...` in the parent. The rule is restricted to parent children and
still excludes parent tag `80`; ordinary TLV scans outside parents retain the exact anchor forms only.

**Narrow graph-tail implicit-anchor rule:** a single tag is accepted without a length only when the following bytes prove a
known two-byte implicit anchor. In `OneEmptyWorksheet_OneGraph.dump`, `85` at `0x29B5` introduces `C0 FF 02 00 41`,
so `85` is implicit and `C0 FF` is the following two-byte TLV; `8C` at `0x2AC4` introduces `C2 01`, so `8C` is implicit
and `C2 01` is a two-byte TLV without a length. This is not a general rule for every tag followed by a byte `>=0xC0`:
high bytes elsewhere are ambiguous payload bytes and remain length-bearing or unknown until a verified anchor proves them.

**Implicit-length tags before following records:** in `OneEmptyWorksheet_OneFunction.opju`, `80` at `0x28D8` precedes the
`81` graph-settings record, `80` at `0x32CB` precedes the `C1 FF` record, and `A0` at `0x344D` precedes the parent at
`0x344E`. The following byte is another tag or breaker start, not a length byte. The gap filler therefore emits each of
these observed `80`/`A0` forms as an `ImplicitLengthTLVRecord` with an empty payload and a next offset one byte later.
The fallback is restricted to those two tag forms and to a following valid TLV tag or `C1 FF` breaker; other unknown
regions, including multi-byte-length records, remain unchanged.

**C0 FF load rule:** `C0 FF` is a two-byte TLV tag. When the following byte is below `0x80`, it is the payload
length of that TLV and the load follows; for example `C0 FF 05 F4 01 FF 00 F7` at `0x2966` has a five-byte payload,
and `C0 FF 0C ...` at `0x2976` has a twelve-byte payload. When the following byte is `0x80` or higher, `C0 FF` has
no length byte and that following byte begins the next record; `C0 FF` at `0x298E` is followed by `88 01 02`, for
example. This rule also removes the false parent at `0x29A3`: `C0 FF 08 00 00 80 3F 00 00 80 3F` at `0x299A`
consumes eight payload bytes through `0x29A4`, while the TLVs `87 06 ...` begin at `0x29A5`.

**Standalone graph 81 compressed block:** in the graph-tail region, `81` can introduce a compressed settings block.
The following base-128 integers are the uncompressed and compressed lengths. In `OneGraph` and
`OneEmptyWorksheet_OneGraph`, `81 A2 04 95 01 60 07` means uncompressed length `546`, compressed length `149`, and
149 bytes of LZ4 data beginning with `60 07`; the block is followed by three zero bytes. The rule validates the block
through LZ4 decoding and retains the same `GraphCompressedSettingsRecord` type as the graph-settings framing.

**91 0A variable-block breaker:** where `91 0A` is followed by a valid variable-length prefix and that block is
closed by `0A`, the pair is framed as a `TwoByteBreakerRecord` and the following bytes as a
`VariableLengthPrefixedRecord`. It is a context-sensitive rule, not a global interpretation of `91 0A`, because
`91 0A` also occurs in ordinary length-bearing TLVs.

**91 0A zero-padded breaker before a parent:** in `OneEmptyWorksheet_OneFunction`, `91 0A 00 00` at `0x2C8B` is
framed as a `TwoByteBreakerRecord`, including the two zero bytes in its payload. The following `80 34` at `0x2C8F`
is a `ParentRecord` with subheader `03 00 00 07`, six children, and an end at `0x2CC4`. The same shape occurs at
`0x2ED1`. At `0x3109` the same four-byte breaker is followed by the separate separator `00 00 00 00 00 0A` at
`0x310D`, and then by the parent `80 A2 01` at `0x3113`, which ends at `0x31B7`. Recognition requires a valid parent
behind the breaker and any such separator runs, so ordinary `91 0A` TLVs and similar bytes in numeric value data
remain unchanged. At `0x3191`, the child run of that parent continues with `B3 01 0F`, `84 01 01`, `A6 02 80 3F`,
`8F 02 FF FF`, two `83 02 F0 3F` records, `8D 08 31 6F 67 48 CC DB B9 3F`, and `81 04 03 00 00 08`, ending at
`0x31B7`. `B3` is accepted only as a parent-child tag; it is not added to the general TLV tag range.

**BF BF two-byte-tag rule:** `BF BF` is a normal two-byte TLV tag, not automatically a breaker. As with the other
two-byte TLV tags, a following byte at least `0x80` means that the record has no length byte, while a following byte
below `0x80` is the payload length and is followed by that many payload bytes.

**Four-byte patterns behind anchors:** In `OneEmptyWorksheet_OneFunction.opju`, `EA 02 01 58` at `0x2B20`,
`0x2D66` and `0x2F9E` follows a `Separator000ARecord`, while `8C 03 01 58` at `0x31B9` follows an empty `9A`
TLV. The same `9B 04 01 58` pattern follows a separator at `0x292A` in `OneEmptyWorksheet_OneGraph.opju` and at
`0x0771` in `OneGraph.opju`. The parser emits a `FourBytePatternRecord` whose payload is exactly those four bytes;
the following `80 09` is parsed separately. Recognition is restricted to these observed patterns and anchors.

At `0x292A` the bytes are not evidence for a missed parent. The four-byte prefix `9B 04 01 58` is a
`FourBytePatternRecord`; the following `80 09` starts a nine-byte TLV at `0x292E`, whose payload begins
`98 03 40 B3 BE`. The `80 05 BE 04 00 00 03` at `0x2939` has a complete boundary. `BF 02 00 51` at
`0x2940` is a plain TLV with tag `BF`, and `C0 11 05 72 00 01 00 01` at `0x2944` is the established two-byte-tag TLV
form. Ordinary TLVs continue to `0x2966`, where `C0 FF` starts opaque/byte-counted-style data. No complete candidate
parent record has been found that starts before `0x292A` and owns this region, so these breakers and two-byte tags remain
bounded graph-tail records/unknown regions, not assumed children of a parent. Neither `0x29A3` nor `0x29F1` is a parent:
the former lies inside a C0 FF load and the latter starts a run of ordinary TLVs.

---

## Terminated TLV runs following parent records

In `6F04725169C722D36E84234E8521A105C1448E3EDFD92847C11EE637C8280B23.opju` (4.3683),
parent records are followed by separately framed TLVs and the four-byte sequence `0A 00 00 00`.
At `0x5D1` the run is `AA 00 80 05 03 32 34 30 8E`, followed by four zero bytes and the
terminator. At `0x6C5`, `0x734`, and `0x80B`, an `85` TLV is followed immediately by the
terminator. The contents and ownership of these trailing records remain unresolved.

The gap scanner recognizes such a run only immediately after a parsed parent, when its single-byte
lengths fit in the gap and the complete terminator is present. It allows `AA` in this context without
expanding the globally recognized tag range. Any zeros between the TLVs and terminator are emitted as
`ZeroBytesFillerRecord`, and the four terminator bytes as `Separator000ARecord`. Incomplete or invalid
runs remain unknown; a candidate parent takes precedence over a trailing TLV.

---

## Differences observed in format 4.3380

The 14 paired integration fixtures in `4.3380` and `4.3683` describe the same worksheet and matrix content. The
following differences are observed in those files; they do not establish the boundaries of other format versions.

- The preview TLV tag is `84` rather than `81`. The window description is followed by an `8F` marker and the
  length-prefixed long-name/comment block; in `4.3683` a separate length-prefixed block precedes that text block.
- At the end of worksheet and matrix sheet descriptions, `94 04 FF FF 01` lies inside the parent boundary and the
  following `00` lies outside it, immediately before the name length and name. The usual newer name tag is absent.
- The matrix coordinate prefix after `91 02 X1` (and similarly for `X2`, `Y1`, `Y2`) is `A6 01 28 90 00 80`,
  rather than `A6 01 28 94 01 FF 92 00 80`. The subsequent value encoding is shared.
- The results-log description ends in `A5` rather than `B5`. The project-tree folder marker starts with
  `0A 02 07` rather than `0A 04 07`, and the file and subfolder counts follow the properties block without the
  newer entries marker `04 A1 01 64 80 0A 02 75 62 0A`.
- Some column designations use flag `02`, and `WksThreeGroups` uses dataset subtype `70` with base type `01` and
  width `08` for double data; the decoded blocks contain the same values as their newer counterparts.

The parser selects these layouts from the header version, preserves the split sheet prefix and window marker as raw
records, and applies the same model and value assertions to each paired fixture. Marker-corruption tests verify that
the older framing is not accepted when damaged.
