# Changelog

## 0.1.2

- Added optional temporary alternating signals for one-lane construction-zone flow.
- Improved temporary signal visuals and refresh behavior.
- Improved generated cones, barricades, road-work signs, maintenance truck details, and repair patches.
- Extended generated work zones across most of the selected road segment.
- Added stronger entry controls for red-light one-lane approaches.
- Removed the extra construction-zone speed limit so closures and signals control traffic behavior.
- Added startup and pre-save cleanup for orphaned construction lane data.
- Fixed save-time cleanup so saving no longer ends an active construction zone while leaving its warning icon behind.
- Updated public package metadata for the open-source MIT release.

## 0.1.1

- Added road-condition weighted placement so damaged roads are preferred.
- Added nearby construction merging so close sites can form larger linked work zones.
- Improved save/load cleanup for stale warning icons and orphaned lane closure data.
- Strengthened closed-lane avoidance with hard restrictions, blocked lane-entry paths, and physical lane blockers.
- Improved full-segment visual layouts with longer cone lines, barricades, signs, and repair patches.
- Restored safer old-style police and road maintenance support dispatch behavior.
- Kept the emergency corridor experiment disabled while construction stability is tested.

## Local Test Build

- Added private local test metadata for the in-game local mod cache.
- Reworked small two-way construction zones to test a hidden one-lane layout with temporary traffic-light props.
- Reduced the borrowed-open-lane experiment so temporary lanes keep their original direction and turn data instead of being forced into generic straight lanes.
- Reversed the temporary borrowed lane curve when needed so opposite-direction cars face the correct way on the open lane.
- Added phase-based entry blocking so cars cannot enter the one-lane work section from the red-light side.
- Added an all-red clearance window between one-lane light phases so cars already in the work section can clear before the opposite side gets green.
- Added stronger red-side one-lane entry gates using short lane blockage, connection blocking, and invisible lane blockers.
- Removed the hard one-lane entry blockers from alternating-light mode so vehicles are not forced into stuck/despawn cleanup.
- Fixed temporary one-lane traffic-light props not refreshing when the alternating phase changes.
- Restored strict one-lane entry gates because the relaxed no-despawn test allowed vehicles to phase through opposing traffic.
- Removed the extra construction-zone speed limit so cars are controlled by closures and signals without a forced slowdown.
- Improved generated construction assets with richer cones, barricades, road-work signs, temporary signal heads, and maintenance truck details.
- Switched temporary signal visuals to built-in CS2 traffic-light prefabs when available and removed the blocky generated equipment prop from generated work zones.
- Added startup and pre-save cleanup for orphaned construction lane data.
- Fixed save-time cleanup so saving no longer ends an active construction zone while leaving its warning icon behind.
- Added invisible physical lane blockers so closed lanes behave more like occupied lanes.
- Extended generated work zones across most of the road segment.
- Improved generated cone taper, barricade, sign, and road repair patch placement.
- Prepared source-code notes and license for a later public source release.
