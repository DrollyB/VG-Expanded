Absolution Dronebay Edition v1.5.1 - Clean Logging Source Package

Base: v1.5.0 source revision (based on v1.4.2).

Changes in v1.5.1:
- Removes verbose scene-state, menu-visibility, shipyard-registry, hardpoint, and tooltip diagnostic logging.
- Removes diagnostic-only tooltip tracing Harmony hooks and hardpoint SetItem diagnostic hook.
- Retains one concise startup log entry.
- Preserves the v1.5.0 blueprint eligibility behavior and all v1.4.2 ship, hardpoint, tooltip, shipyard, and Main Menu fixes.
- No intended gameplay or ship configuration changes.

Blueprint behavior retained from v1.5.0:
- The custom ship has its own blueprint identity (noBlueprint=false).
- Absolution's noRandomSpawn value remains unchanged; a targeted postfix adds the custom ship to Trading Guild eligible stock when vanilla blueprint, size, and unlock checks pass.
- Vanilla blueprint-piece creation, drop and store-stock rolls, piece counts, and price calculation are retained.
- The copied Absolution ship role retains the 14-piece size category.

Build requirements:
- Windows / Visual Studio with .NET SDK supporting netstandard2.1.
- GameRoot: Y:\SteamLibrary\steamapps\common\Vanguard Galaxy
- BepInEx 5.4.23.5 and game managed assemblies available at the established paths.

Important: Source package only. It has not been compiled or tested in-game here. Keep the v1.4.2 DLL as the known-good rollback until this revision is built and verified.
