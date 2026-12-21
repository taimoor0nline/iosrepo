#pragma once
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <inttypes.h>

inline uint16_t frame_crc(const char* data, size_t length) {
    uint16_t crc = 0xffff;
    for (size_t i = 0; i < length; ++i) {
        crc ^= static_cast<uint16_t>(static_cast<uint8_t>(data[i])) << 8;
        for (unsigned bit = 0; bit < 8; ++bit)
            crc = static_cast<uint16_t>((crc & 0x8000) ? (crc << 1) ^ 0x1021 : crc << 1);
    }
    return crc;
}

inline int observation_frame(char* output, size_t capacity, const char* board, uint32_t sequence, int raw) {
    if (raw < 0 || raw > 1023) return -1;
    const int prefix = snprintf(output, capacity, "AXF1,%s,%" PRIu32 ",%d", board, sequence, raw);
    if (prefix < 0 || static_cast<size_t>(prefix) >= capacity) return -1;
    const int suffix = snprintf(output + prefix, capacity - prefix, ",%04X\n",
                                static_cast<unsigned>(frame_crc(output, prefix)));
    if (suffix != 6 || static_cast<size_t>(prefix + suffix) >= capacity) return -1;
    return prefix + suffix;
}
