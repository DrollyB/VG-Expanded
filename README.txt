Absolution Dronebay Edition v1.5.0 - Source Package

Base: user-confirmed working v1.4.2 source.

Changes in v1.5.0:
- Enables the custom ship's own blueprint identity by setting noBlueprint=false.
- Retains Absolution's noRandomSpawn setting so normal random ship spawning is not changed.
- Adds a targeted Harmony postfix to ShipBlueprintCostCalculator.GetEligibleShips(int).
  It appends only the registered Absolution Dronebay Edition when it passes the
  vanilla blueprint eligibility, supported-size, and unlock-level checks. This
  bypasses only the vanilla noRandomSpawn exclusion for Trading Guild blueprint stock.
- Vanilla ShipBlueprintPiece creation, 5% destroyed-ship drop roll, Trading Guild
  stock-generation odds, piece count, and price calculation are not replaced.
- Preserves v1.4.2 tooltip, hardpoint, shipyard registry, and Main Menu visibility fixes.

Blueprint behavior expected from the vanilla source:
- The custom ship uses its own identifier, so pieces belong to
  "Absolution Dronebay Edition" and do not count toward the original Absolution.
- Its copied Absolution ship role determines the same size category and 14-piece
  requirement as the original Absolution.
- Piece value is calculated by vanilla from 10% of the custom ship's shipCost,
  divided by the required piece count. The Absolution cost multiplier and shop
  data are retained from the original.

Build requirements:
- Windows / Visual Studio with .NET SDK supporting netstandard2.1.
- GameRoot in the project file is set to the user's established install path:
  Y:\SteamLibrary\steamapps\common\Vanguard Galaxy
- BepInEx 5.4.23.5 and the game's managed assemblies must be present there.

Important: This is a source revision, not a compiled or in-game-tested release.
The compiler and game runtime were not available in this environment. Build and
verify before installing. Keep v1.4.2 as the known-good rollback DLL.
