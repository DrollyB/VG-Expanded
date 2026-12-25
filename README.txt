Absolution Dronebay Edition — Clean Runtime Build v1.4.1

This is the user-tested v1.4.1 project with diagnostic/testing output removed.

Runtime behavior retained:
- Creates the separate Absolution Dronebay Edition ship.
- Uses the Redemption visual model and drone-bay mechanism.
- Uses Absolution commercial/unlock settings.
- Retains the six standard Large module slots plus the Large DroneBay and removes the HangarBay.
- Retains three Large weapon hardpoints.
- Retains the root and hardpoint generic-tooltip suppression fixes while preserving ItemTooltipSource.
- Retains the Shipyard registry guard and storyteller availability patch.
- Hides only the persistent custom ship's renderers while SceneManager.GetActiveScene() is exactly "Main Menu".
- Restores the original renderer enabled states outside the Main Menu.

Logging changes:
- Removed tooltip hover tracing and the diagnostic Harmony hooks for TooltipSource, UITooltip, and CompareTooltip.
- Removed scene-state snapshots and routine menu-visibility status output.
- Removed routine ship registration, hardpoint setup, and successful patch-installation details.
- Retained one concise plugin-loaded message.
- Retained warnings and errors for actual failures or missing required runtime components, so problems can still be diagnosed.

Build:
1. Extract the ZIP and open the solution in Visual Studio.
2. Confirm GameRoot in the .csproj points to your Vanguard Galaxy installation.
3. Build the project.
4. Replace the existing AbsolutionDronebayEdition.dll in BepInEx/plugins with the newly built DLL.
5. Confirm the game loads Absolution Dronebay Edition 1.4.1.

The plugin version remains 1.4.1 because this is a logging cleanup, not a gameplay/runtime feature revision. The submitted v1.4.1 was the user's known-good version; this cleaned source has not yet been compiled or tested in-game. Keep the original ZIP as a rollback copy.
