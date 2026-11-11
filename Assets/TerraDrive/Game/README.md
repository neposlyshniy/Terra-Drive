# Terra Drive game shell

Open Assets/Scenes/MainMenu.unity and enter Play Mode. The build starts from this scene.

The fixed menu viewpoint and the cockpit both use VehicleXRMode. F8 requests OpenXR, F9 enables the desktop head preview. Scene transfer remembers the selected view and lets each scene dispose its own XR session before the next owner starts. Real headset transitions still need a Quest Link test.

World Menu.prefab contains the world-space canvas and eight reusable styled buttons. The controller changes their text and actions for the main screen, level selection, settings, pause and completion screens. Keyboard navigation uses arrows, Enter and Escape. Mouse input is available in desktop and head-preview modes.

The cockpit panel uses Cockpit Menu.mat, a stereo-compatible unlit UI shader with depth testing disabled. The roll cage cannot obscure menu text. Its transform is still world-space, positioned once from the view and carried by the seat anchor; it never follows every head turn. MainMenu keeps the ordinary depth-tested material.

## Wheel menu buttons

Select Auto or MOZA in Settings, then open the MOZA button screen. Select an action with Enter and press the corresponding wheel button. Left clears a selected binding. Escape cancels capture. Readings come from the existing MozaDrivingInput button frames. The default bindings asset intentionally leaves all six actions unassigned until actual device button numbers are confirmed.

Assignments stored by a player override the initial MOZA Menu Buttons.asset values. Keyboard remains available. The gameplay handbrake remains Space.

## Pause and finish

VehicleMenuStop owns a VehicleInput control lock with a progressively applied service-brake command. A bounded continuous force eases the final low-speed movement before both service brake and the existing handbrake hold the stationary car. Physics, head tracking and telemetry continue at normal time scale. Unlocking uses VehicleInput's existing pedal-release gate.

In the last 65 metres of a validated run, a scoped VehicleInput command filter progressively limits approach speed to fit the existing finish run-out. The filter retains the player's steering and stronger manual braking. It is removed on pause, completion, leaving the approach and scene teardown.

Forest Valley has one finish trigger near the route end. RouteFinish tracks forward progress from the start, rejects large station jumps and requires the original buggy Rigidbody, sufficient route coverage and forward velocity. Completion is saved once the finish is accepted. Buttons for scene transfer become available after the car stops.

## Catalog and persistence

TerraDrive Levels.asset controls level IDs, names, descriptions and full scene paths. Level 1 is playable, Level 2 and Level 3 have empty scene paths. Finishing each level unlocks the next. Empty or unregistered paths display an in-development message.

To add a future level, create its scene separately, assign its full scene path in the catalog, add it to Build Settings and connect a GameFlow, VehicleMenuStop and appropriate RouteFinish. Keep the same catalog and world menu prefab. SceneTransfer loads in Single mode.

GameSave uses versioned PlayerPrefs JSON with completed levels, volume settings, input mode and button bindings. Tools > Terra Drive > Game > Reset player progression asks for confirmation and preserves settings.

Automated checks use unique QA profiles via GameFlow.ReloadProfile. They never clear the Player profile. A Play Mode restart selects Player again.

Engine volume is applied through BuggyEngineAudio.UserVolume. Master volume uses AudioListener.volume. Source clips and powertrain behavior are independent of the menu.

VehicleXRMode.ShowDesktop checks whether the cameras and origin still exist during scene unloading. This guards scene destruction order without changing tracking, seating or camera motion.

## Manual acceptance

1. Open MainMenu, press Play. Use arrows / Enter / Escape or click buttons in desktop mode.
2. Start Forest Valley, press I to start the engine, F to select Forward, W to accelerate. Existing S brake, Space handbrake and N/B selector keys remain unchanged.
3. Escape opens pause and progressively stops the car. Resume is available after stopping. Release pedals/steering before driving again.
4. Follow the existing route to its end. The last section slows the approach; finish saves completion and opens the next, still unavailable, route.
5. Use F9 for the existing head preview, F8 for the existing OpenXR mode. In Settings, reposition only the menu if needed.
6. Confirm readable text, stereo depth, physical button numbers, scene transitions and stopping comfort in Quest Link before any platform session. These cannot be certified by desktop tests.

## File map

- GameFlow.cs: screens and game state; MenuInput.cs: common menu actions; MenuPanel.cs: world UI and mouse navigation.
- SceneTransfer.cs: asynchronous scene changes and view-mode transfer; LevelCatalog.cs: route definitions; GameSave.cs: local profile persistence; MenuButtonBindings.cs: initial physical button assignments.
- RouteFinish.cs: validated route completion; VehicleMenuStop.cs: command lock, approach braking and stationary hold.
- CockpitMenu.shader and Content/Cockpit Menu.mat: readable world UI inside the roll cage.
- Content/World Menu.prefab, Menu Corners.asset, Menu Clearing Terrain.asset, MOZA Menu Buttons.asset and TerraDrive Levels.asset: authored presentation and configuration assets.
- ../Editor/GameShellBuilder.cs: initial scene/UI assembly; ../Editor/GameShellTools.cs: confirmed progress reset and bindings Inspector.
- Assets/Scenes/MainMenu.unity: new presentation scene. Forest Valley receives only the new Game Flow root, menu prefab and finish trigger.
- Existing VehicleInput.cs gains scoped commands/filtering for menu stopping; BuggyEngineAudio.cs gains a user-volume multiplier; VehicleXRMode.cs gains unload-time null guards. Engine/CVT tuning, wheel physics, hands, surfaces and telemetry are unchanged.
- ProjectSettings/EditorBuildSettings.asset registers MainMenu first and Forest Valley second, preserving SampleScene's existing disabled entry.
- Validation.md records the Play Mode checks and limitations. Unity .meta files accompany the new assets.
