# Try Noodle on a practice map

**The practice launcher creates a new city each time.** It starts a paused Plains map with unlocked tiles, builds sample roads on a level patch of land and opens a preview. A normal new map or existing save starts with its own roads. The regular mod never adds practice roads to a city.

## Open the map

Use a Windows source checkout with the [Cities II mod tools](testing.md#build-a-windows-copy) installed. Start Steam, close Cities II and make sure the game’s local Mods folder is empty. The launcher stops if it finds local files, another session or a pending game startup command.

1. Open [Play-Noodle.cmd](../Play-Noodle.cmd) from the checkout. Leave the launcher window open until the game exits.
2. Wait for the first preview. Open **? Help** in the tool panel for 26 examples and two camera shortcuts.
3. Choose **Move a group** for a three-node preview, **Slide road ends** to compare **Fixed** with **Allow slide**, or **Parallel copy** to add a second carriageway. **Slope down** shows a dip with a level section.
4. Try the different examples before building. Each example replaces the draft, and several use the same roads. To restore them, quit without saving and launch a fresh session.

The stock launcher uses unlimited money and disables autosave, audio and the subscribed-mod database for this session. On exit it moves its temporary files back into `artifacts/sessions` in the checkout. It leaves your chosen playset alone.

## Pick a starting exercise

Run one command from the checkout in PowerShell. Each starts its own session.

| To try | Command |
| --- | --- |
| A one-lane ramp between existing roads | `.\Play-Noodle.cmd` |
| A full-width connection | `.\Play-Noodle.cmd -Through` |
| A loop between straight approaches | `.\Play-Noodle.cmd -Loop` |
| A loop with room to slide both joins | `.\Play-Noodle.cmd -Slide` |
| A return below the entry | `.\Play-Noodle.cmd -ReturnLoop -LoopUnder` |
| A crossing in left-hand traffic | `.\Play-Noodle.cmd -Flyover -Left` |
| A finite construction budget | `.\Play-Noodle.cmd -Finite` |

[Play-Development.cmd](../Play-Development.cmd) is for a locally cached playset named **Development Playset**. It stages temporary copies of the enabled packages for compatibility testing. The stock launcher works without that playset.

## Use your own map

Open the regular mod in any city. To reproduce a practice exercise, place the starting roads with the game’s road tool first. For a simple split, build an open-ended three-lane one-way highway, choose **Ramp**, click the outgoing end and select **Remove** with a one-lane ramp. Check that the preview leaves two through lanes before choosing **Build**.

[Tool guide](https://github.com/akshayverma1/Noodle/wiki) · [Build and test](testing.md) · [Back to Noodle](../README.md)
