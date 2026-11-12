> Historical initial-shell report. The current UI and finish behavior are documented in VisualRefreshValidation.md. The old pre-finish approach braking described below has been removed.

# Game shell validation — 2026-11-12

Unity 6000.3.17f1, Editor Play Mode, Kitwright Unity MCP. All progression tests used unique QA PlayerPrefs profiles. The Player profile was not cleared. No physical Quest, MOZA, Thrustmaster or motion platform was tested.

## Completed checks

- Full cycle: 30 assertions passed. Main menu, actual keyboard navigation, volume settings, confirmation, locked levels, asynchronous loading, exactly one gameplay buggy and XR owner, engine initially Off, I ignition, driving, pause, gradual stop, live head preview and fresh motion telemetry, resume release gate, settings parent screen, retry, early-finish rejection, physical traversal of the existing route to the actual finish trigger, completion only once, next unlock, missing-scene message, return to menu, persistence and Editor quit.
- The full route was driven through the existing VehicleInput and SoftwareSimulator MOZA source. The test driver observes the existing release gate after a stale input sample. An earlier test timed out because it kept simulated pedals pressed after that protection engaged. No protection was removed.
- Wheel menu: 10 assertions passed, including held Submit on connection, navigation, adjustment, Back, live button capture, saving, disconnect and reconnect without replaying Submit. QA button numbers were confined to the test profile; shipped defaults remain unassigned.
- Saved completion and volumes were reloaded after exiting and re-entering Play Mode.
- Actual F9 keyboard event activated HeadPreview; one XR owner, live camera and seat-carried pause panel were observed.
- Stopping on the existing approximately 13.4 degree spawn slope settled below 0.006 km/h. A separate stop-profile run measured a peak deceleration around 3.7 m/s²; the full cycle measured around 3.0 m/s². These are sampled Editor observations, not a hardware comfort guarantee.
- High-speed approach on a temporary flat Play Mode pad: initial condition 55.8 km/h, speed at test finish line 4.77 km/h, stop 1.17 m after line, peak sampled deceleration 3.18 m/s², final speed 0.0012 km/h. The fixture set initial velocity once; production stopping uses commands and bounded forces, never velocity assignment. The pad was removed by scene reload.

## Visual review and defects found

MainMenu and level selection were rendered and inspected. The original cockpit screenshot exposed roll-cage occlusion of the pause heading. The cockpit-only world UI material was added to keep the menu legible. A scene-unload Camera MissingReferenceException was traced to VehicleXRMode restoring a camera after its destruction; null guards were added and subsequent scene reloads checked.

The corrected cockpit pause and finish panels were rendered and inspected. The custom shader reported zero compiler messages. After the fixes, pause/resume, engine start, live audio volume (0.95 engine / 0.90 master in the QA profile), active F/N/R glyph, valid fresh telemetry and return from finish to MainMenu were observed. MainMenu had zero Rigidbody objects, zero gameplay controllers, one XR owner and one active camera. Unity reported no compilation errors or warnings and no new Console errors or warnings.

A real Input System mouse event clicked the world-space Settings button successfully. Separate save checks confirmed the complete 1 → 2 → 3 unlock chain and reset preserving volume. These did not create scenes for Level02 or Level03.

Screenshots are under Library/KitWrightMcp/Screenshots/TerraDrive-*. They are local development evidence and are not imported gameplay assets.

## Physical acceptance still required

Quest Link stereo readability and world depth, OpenXR transitions with an actual runtime, button numbers and reconnect behavior on the actual MOZA wheel, analogue pedal release, Thrustmaster selector interoperability, performance measurements and motion-platform stopping comfort. Existing telemetry transport and hardware-output policy were preserved. Do not enable platform output based solely on these Editor results.
