"""Read named PE exports as bytes; never load or execute the audited DLL."""
import struct


def named_exports(data):
    def fields(fmt, offset):
        size = struct.calcsize(fmt)
        if offset < 0 or offset + size > len(data):
            raise ValueError('PE field outside file')
        return struct.unpack_from(fmt, data, offset)

    if data[:2] != b'MZ':
        raise ValueError('Missing DOS signature')
    pe, = fields('<I', 0x3c)
    if data[pe:pe + 4] != b'PE\0\0':
        raise ValueError('Missing PE signature')
    sections, = fields('<H', pe + 6)
    optional_size, = fields('<H', pe + 20)
    optional = pe + 24
    magic, = fields('<H', optional)
    directory_offset = {0x10b: 96, 0x20b: 112}.get(magic)
    if directory_offset is None or optional_size < directory_offset + 8:
        raise ValueError('Unsupported or truncated optional header')
    directory_count, = fields('<I', optional + directory_offset - 4)
    headers_size, = fields('<I', optional + 60)
    if not 1 <= sections <= 96 or headers_size > len(data):
        raise ValueError('Invalid PE section/header bounds')
    section_rows = []
    for index in range(sections):
        offset = optional + optional_size + index * 40
        _, virtual_address, raw_size, raw_pointer = fields('<IIII', offset + 8)
        if raw_pointer + raw_size > len(data):
            raise ValueError('Section raw data outside file')
        section_rows.append((virtual_address, raw_size, raw_pointer))

    def mapped(rva, length):
        candidates = []
        if rva < headers_size:
            candidates.append((rva, headers_size))
        for address, size, pointer in section_rows:
            if address <= rva < address + size:
                candidates.append((pointer + rva - address, pointer + size))
        if len(candidates) != 1:
            raise ValueError('Unmapped or ambiguous PE RVA')
        start, end = candidates[0]
        if start + length > end or start + length > len(data):
            raise ValueError('PE RVA range outside initialized data')
        return start, end

    if directory_count == 0:
        return ()
    directory_rva, directory_size = fields('<II', optional + directory_offset)
    if directory_rva == 0 and directory_size == 0:
        return ()
    if directory_rva == 0 or directory_size < 40:
        raise ValueError('Invalid export directory')
    directory, _ = mapped(directory_rva, 40)
    function_count, count, functions_rva, names_rva, ordinals_rva = fields('<IIIII', directory + 20)
    if function_count > 1_000_000 or count > 1_000_000:
        raise ValueError('Export count exceeds evidence parser budget')
    if count == 0:
        return ()
    mapped(functions_rva, function_count * 4)
    names, _ = mapped(names_rva, count * 4)
    ordinals, _ = mapped(ordinals_rva, count * 2)
    result = []
    for index in range(count):
        ordinal, = fields('<H', ordinals + index * 2)
        if ordinal >= function_count:
            raise ValueError('Export ordinal outside function table')
        name_rva, = fields('<I', names + index * 4)
        start, end = mapped(name_rva, 1)
        stop = data.find(b'\0', start, min(end, start + 4096))
        if stop <= start:
            raise ValueError('Missing bounded export name terminator')
        try:
            result.append(data[start:stop].decode('ascii'))
        except UnicodeDecodeError as error:
            raise ValueError('Non-ASCII export name') from error
    if len(set(result)) != len(result):
        raise ValueError('Duplicate named PE export')
    return tuple(result)
