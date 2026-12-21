// Compile the production loop against host-only Arduino input and output.
#include "main.cpp"

int main() {
    setup();
    assert(baud == 115200 && bits == 10);
    sequence = UINT32_MAX - 511;
    for (synthetic_adc = -1; synthetic_adc <= 1024; ++synthetic_adc) {
        loop();
    }
    assert(reads == 1026 && delays == reads);
    assert(frames == 1024 && sequence == 512);

    // The formatter must reserve a terminator even for the longest frame.
    char buffer[64];
    const int length = observation_frame(buffer, sizeof buffer, AXF_BOARD, UINT32_MAX, 1023);
    assert(length > 0 && static_cast<size_t>(length) < sizeof buffer);
    for (int capacity = 0; capacity <= length; ++capacity) {
        assert(observation_frame(buffer, capacity, AXF_BOARD, UINT32_MAX, 1023) == -1);
    }
    assert(observation_frame(buffer, length + 1, AXF_BOARD, UINT32_MAX, 1023) == length);
}
