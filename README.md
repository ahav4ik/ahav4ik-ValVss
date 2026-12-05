VAL & VSS 0.2.2 for SPT 4.1.6
Author: ahav4ik
Plugin name: ahav4ik-ValVss
GUID: local.valvss.thermalcontrol
License: MIT

INSTALL
1. Close the game.
2. Extract the archive into the SPT root, next to EscapeFromTarkov.exe.
3. The installed file must be:
   BepInEx/plugins/ValVssThermalControl/ValVssThermalControl.dll
4. When updating, replace the previous DLL. Do not keep a second copy.

SETTINGS
Open F12 > VAL & VSS (or Вал и ВСС) > Language / Язык.
English is the default. Select Русский to switch all settings to Russian.
The selected language is saved and changes without restarting the game.

AS VAL and VSS Vintorez have independent settings:
- Disable heat and malfunctions: stops heat accumulation and new malfunctions.
- Disable malfunctions only: keeps actual barrel heat, cooling and glow while
  blocking misfires, feed failures, jams and hard/soft slide malfunctions.
Normal firing wear remains. The first toggle takes priority over the second;
the overridden toggle becomes read-only while retaining its saved value.
Both toggles OFF preserve the current game/mod baseline.

Only the standard gun currently held by the local player is affected.
Bots, other weapons, shared ammunition templates, profiles and item databases
are unchanged. Clear an existing malfunction normally before testing.
No heating-rate or cooling-rate sliders are included in the 0.2.x release.

REQUIREMENTS / COMPATIBILITY
Targets SPT 4.1.6 and the BepInEx/Harmony/ConfigurationManager bundled with it.
BetterBepInEx is optional; live EN/RU switching was also verified against
BetterBepInEx 1.0.3's settings model. No server component is required.
Fika and large weapon overhauls such as Realism have not been verified.

UPDATE / REMOVE
No configuration file is included, so existing preferences are retained.
Config: BepInEx/config/local.valvss.thermalcontrol.cfg
To uninstall, close the game and remove:
BepInEx/plugins/ValVssThermalControl
Delete the config separately only if you also want to reset preferences.

VERSION 0.2.2
Publication metadata now uses the author-prefixed name ahav4ik-ValVss.
Gameplay and localized F12 controls are unchanged from 0.2.1.

VALIDATION
Built against SPT 4.1.6. See VALIDATION.txt for the exact test result and hash.
Automated tests do not establish live Unity rendering or live firing behavior.
