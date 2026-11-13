# Forest Valley finish clearing

The finish line is at station **323.05 m**, about 14.3 m before the old centreline endpoint.
The route guide now ends at **352.31 m**: **29.26 m** of prepared run-out follows the gate.
Only the final clearing is altered. The original 337.31 m route points are retained and a 15 m extension is appended.

## Scene objects

- `Forest Valley - linear forest v3/Forest finish clearing`: timber gate, low finish markers, rails, signs, road apron, wheel traces, existing-pack vegetation and stones.
- `Terra Drive - Game Flow/Forest Valley - finish zone`: the existing finish trigger, now aligned to the gate. Its thin box is 7.2 x 4 x 0.3 m.
- `Faded finish line - trigger plane`: the visible ground line inside the clearing group.

All these objects are editable in the Inspector. If moving the gate manually, move the trigger and ground line with it.
The overhead inscription is supplemented by two low wooden markers: the buggy's real roll cage occludes the overhead sightline from the default seated position. Camera and seat transforms are unchanged.

## Ground and resources

`Finish clearing Terrain.asset` is a local copy of the existing Terrain data. About 0.81% of height samples are changed around the finish; dimensions, layers, and the original Terrain asset are preserved.
The existing covered-road material is reused, including its surface coverage. Imported nature assets and materials are reused without editing their originals.
The old final road tile `Road 331-343 m` is retained but its renderer/collider are disabled: the new apron replaces it, avoiding its protruding end lip.
Only the old end safeguards obstructing the extended clearing are opened. Other route boundaries remain.

## Completion and braking

The existing coverage, vehicle identity and forward-direction checks remain. Collider overlap alone is insufficient: the buggy reference point must cross the gate plane before completion is accepted.
`VehicleMenuStop` uses separate confirmed-finish values: 0.55 service brake, 0.65 s brake rise, 5 m/s² nominal controller deceleration. These are input/control settings, not changes to WheelCollider or engine physics. The existing pause values remain 0.22 / 0.8 s / 2.2 m/s².
Throttle is locked only after accepted completion. Existing finish UI, saving and holding brakes are reused. No velocity reset, teleportation or hardware commands are added.

## Play Mode verification

Repeated full-route drives use the existing MOZA software input backend and isolated `QA_FinishZone_*` save profiles. Production hardware is not used.

| Actual entry speed | Approximate braking path along route | Result |
|---|---|---|
| 21.6 km/h | 5.9 m | Pass |
| 38.5 km/h | 13.0 m | Pass |
| 54.2 km/h, full throttle approach | 22.7 m | Pass |

Route stations are sampled at roughly 0.65 m intervals; distances are approximate. A test request of 56 km/h does not mean that speed was reached: the fastest measured approach was about 54.2 km/h. Velocity was never assigned to manufacture a faster test.
At full throttle the buggy stopped near station 345.76 m, leaving about 6.55 m from its reference point to the guide end. Peak measured deceleration was about 6.94 m/s² after removing the old road lip. All wheels remained grounded at rest, with no overturn or departure from Terrain.
Before the line controls remained unlocked; after it throttle was zero, progress saved, finish UI shown, and telemetry fresh during active simulation.

Reports: `Library/FinishZoneReview/Test-20.json`, `Test-40.json`, `Test-56.json`.
Images: `Library/FinishZoneReview/FinishZone-Road-25m.png`, `FinishZone-Overview.png`; cockpit captures in `Library/TerraDrive/UIReview/FinishZone-*-CabinApproach.png` and `FinishZone-*-Finished.png`.

To repeat the maximum approach check, enter Play Mode and run `Tools/Terra Drive/Finish/Play test maximum-speed completion`. This reloads the same Forest Valley scene, traverses the route through software input, saves a QA report and leaves the stopped vehicle at the finish.

Quest visibility/comfort, actual MOZA/Thrustmaster controls, platform acceleration mapping and safe 4DOF completion still require real equipment. The memory-only telemetry source and explicit-start TEST transport are unchanged; no platform power or stop commands are sent.

## Changed files

- `Assets/Scenes/Level01_ForestValley.unity` — local finish objects, route extension, copied Terrain reference, trigger placement and replaced end tile.
- `Assets/TerraDrive/Game/RouteFinish.cs` — actual reference-point crossing of the finish plane.
- `Assets/TerraDrive/Game/VehicleMenuStop.cs` — independent finish-only brake settings.
- `Assets/TerraDrive/Editor/ForestFinishAuthoring.cs` — local environment authoring with Undo and preserved original assets.
- `Assets/TerraDrive/Editor/ForestFinishValidation.cs` — reproducible Play Mode route drives, reports and captures.
- `Assets/TerraDrive/Runtime/ForestTrailLettering.cs` — event-driven dynamic font atlas binding for world lettering.
- This `Finish` folder — apron/line/trace meshes, timber and paint materials, depth-tested stereo-compatible lettering shader and copied Terrain data.

Menus, loading screens, engine/CVT, WheelCollider settings, input/SDK files, original road-surface resources and motion telemetry files are unchanged.
