#pragma once

// Only the observer's input and serial output exist in this host fixture.
// A0 is a symbolic test value. No GPIO, real-time clock or serial port is used.
#include <cassert>
#include <cstdint>
#include <cstdio>

constexpr int A0 = 1;
static int synthetic_adc;
static unsigned baud, bits, reads, delays, frames;

struct SerialCapture {
    void begin(unsigned speed) { baud = speed; }
    void write(const uint8_t* data, size_t length) {
        assert(length > 0 && length < 64 && data[length - 1] == '\n');
        const size_t written = std::fwrite(data, 1, length, stdout);
        assert(written == length);
        ++frames;
    }
};

static SerialCapture Serial;
static void analogReadResolution(unsigned resolution) { bits = resolution; }
static int analogRead(int pin) {
    assert(pin == AXF_ADC_PIN);
    ++reads;
    return synthetic_adc;
}
static void delay(unsigned milliseconds) {
    assert(milliseconds == 1000);
    ++delays;
}
