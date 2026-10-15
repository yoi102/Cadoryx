"""Malformed PE evidence must not manufacture a successful export inventory."""
import struct
import unittest
from pe_export_evidence import named_exports


def fixture(magic=0x20b):
    data = bytearray(0x800)
    data[:2] = b'MZ'
    struct.pack_into('<I', data, 0x3c, 0x80)
    data[0x80:0x84] = b'PE\0\0'
    struct.pack_into('<H', data, 0x86, 1)
    struct.pack_into('<H', data, 0x94, 240)
    struct.pack_into('<H', data, 0x98, magic)
    struct.pack_into('<I', data, 0x98 + 60, 0x200)
    directory = 112 if magic == 0x20b else 96
    struct.pack_into('<I', data, 0x98 + directory - 4, 16)
    struct.pack_into('<II', data, 0x98 + directory, 0x1000, 0x100)
    data[0x188:0x190] = b'.edata\0\0'
    struct.pack_into('<IIII', data, 0x190, 0x600, 0x1000, 0x600, 0x200)
    struct.pack_into('<IIIII', data, 0x200 + 20, 2, 2, 0x1040, 0x1050, 0x1060)
    struct.pack_into('<II', data, 0x240, 0x1200, 0x1210)
    struct.pack_into('<II', data, 0x250, 0x1080, 0x10a0)
    struct.pack_into('<HH', data, 0x260, 0, 1)
    for offset, name in ((0x280, b'occtsharp_before\0'), (0x2a0, b'occtsharp_after\0')):
        data[offset:offset + len(name)] = name
    return data


class PeExportEvidenceTests(unittest.TestCase):
    def test_both_optional_header_formats(self):
        for magic in (0x10b, 0x20b):
            with self.subTest(magic=magic):
                self.assertEqual(('occtsharp_before', 'occtsharp_after'), named_exports(bytes(fixture(magic))))

    def test_bad_signatures(self):
        for offset in (0, 0x80):
            data = fixture(); data[offset] = 0
            with self.subTest(offset=offset), self.assertRaises(ValueError):
                named_exports(bytes(data))

    def test_truncated_headers(self):
        for length in (0, 2, 63, 0x84, 0x98, 0x188, 0x200):
            with self.subTest(length=length), self.assertRaises(ValueError):
                named_exports(bytes(fixture()[:length]))

    def test_unbounded_export_count(self):
        data = fixture(); struct.pack_into('<I', data, 0x200 + 24, 1_000_001)
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_unmapped_name_rva(self):
        data = fixture(); struct.pack_into('<I', data, 0x250, 0xffffffff)
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_out_of_range_ordinal(self):
        data = fixture(); struct.pack_into('<H', data, 0x260, 2)
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_duplicate_named_exports(self):
        data = fixture(); struct.pack_into('<I', data, 0x254, 0x1080)
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_name_terminator_cannot_escape_raw_section(self):
        data = fixture(); struct.pack_into('<I', data, 0x250, 0x15ff); data[-1] = ord('x')
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_ambiguous_overlapping_section_rva(self):
        data = fixture(); struct.pack_into('<H', data, 0x86, 2)
        data[0x188 + 40:0x188 + 80] = data[0x188:0x188 + 40]
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_non_ascii_name(self):
        data = fixture(); data[0x280] = 0xff
        with self.assertRaises(ValueError): named_exports(bytes(data))

    def test_absent_export_directory_is_empty_not_an_export_claim(self):
        data = fixture(); struct.pack_into('<II', data, 0x98 + 112, 0, 0)
        self.assertEqual((), named_exports(bytes(data)))


if __name__ == '__main__':
    unittest.main()
