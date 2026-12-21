#include <Arduino.h>
#include <stdint.h>
#include <stdio.h>
#include "frame.h"

static uint32_t sequence = 0;

void setup() {
    Serial.begin(115200);
    analogReadResolution(10);
}

void loop() {
    // A board-local, uncalibrated ADC input only. No receiver or control path.
    const int raw = analogRead(AXF_ADC_PIN);
    if (raw >= 0 && raw <= 1023) {
        char frame[64];
        const int length = observation_frame(frame, sizeof(frame), AXF_BOARD, sequence++, raw);
        if (length > 0) {
            Serial.write(reinterpret_cast<const uint8_t*>(frame), static_cast<size_t>(length));
        }
    }
    delay(1000);
}
