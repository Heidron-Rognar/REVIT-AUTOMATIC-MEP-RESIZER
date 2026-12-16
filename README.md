# MEP Resizer

A Revit add-in that sizes the pipes and ducts connected to equipment from connector flows and downstream demands.

You pick the equipment, review or enter a flow for each connected inlet or outlet connector, and set the required flow at any open, uncapped pipe end (a stub-out). Revit-calculated connector flows are prefilled when available. The add-in calculates each connected pipe or duct from those inputs and your sizing rules, shows the proposed sizes, and on request applies them and records design flow, velocity and pressure loss in shared parameters on the pipes and ducts. Flow inputs are temporary for that sizing run; they are not written to family parameters.

## Supported Revit versions

One codebase, one build configuration per version.

| Configuration | Revit | Target framework | Reference assemblies |
| --- | --- | --- | --- |
| `Debug R2022`, `Release R2022` | 2022 | .NET Framework 4.8 | `Nice3point.Revit.Api.*` 2022.1.80 |
| `Debug R2023`, `Release R2023` | 2023 | .NET Framework 4.8 | 2023.1.90 |
| `Debug R2024`, `Release R2024` | 2024 | .NET Framework 4.8 | 2024.3.60 |
| `Debug R2025`, `Release R2025` | 2025 | .NET 8 (`net8.0-windows`) | 2025.4.60 |
| `Debug R2026`, `Release R2026` | 2026 | .NET 8 (`net8.0-windows`) | 2026.4.10 |
| `Debug R2027`, `Release R2027` | 2027 | .NET 10 (`net10.0-windows`) | 2027.4.0 |

Revit 2024 still runs on .NET Framework 4.8 (it moved to .NET 8 with 2025), so the 2024 build targets `net48`.

## Build

Requirements: the .NET SDK (10.0 for the 2027 build, 8.0 for 2025 and 2026; any recent SDK can target `net48`), and NuGet access for the reference assemblies.

```powershell
dotnet build MepResizer.sln -c "Release R2026"      # one version
.\build.ps1                                          # all six versions
.\build.ps1 -Deploy                                  # build and install for the current user
```

In Visual Studio, pick the version in the solution configuration drop-down. `-p:RevitVersion=2024` works with any configuration name.

The output of each version is kept apart:

```
src/MepResizer.Revit/bin/R2026/Release R2026/net8.0-windows/
    MepResizer.Revit.dll
    MepResizer.Core.dll
    MepResizer.addin
    Resources/SizePipes32.png, SizeDucts32.png, RuleSets32.png
```

### Install

Copy the contents of that folder to `%APPDATA%\Autodesk\Revit\Addins\<version>\` (for example `...\Addins\2026\`), or build with `-p:CopyToRevitAddins=true`. The add-in then appears on the **MEP Resizer** tab.

### Install without building

Every [release](https://github.com/Heidron-Rognar/REVIT-AUTOMATIC-MEP-RESIZER/releases) holds a ready-built zip per Revit version and the updater.

1. Download `MepResizerUpdate-v1.zip`, extract it to a folder you keep (for example `Documents\MEP Resizer`) and run `update.cmd`.
2. It shows the latest version and the Revit versions on your computer and asks `Update? (y/n)`. Answer `y` and it installs the add-in into `%APPDATA%\Autodesk\Revit\Addins\<version>`.
3. Run `update.cmd` again whenever you want the newest version. It tells you when there is nothing to do.

Close Revit before updating. The previous installation is copied to `%LOCALAPPDATA%\MepResizer\backup` first.

| Command | Effect |
| --- | --- |
| `update.cmd` | Ask, then install or update |
| `update.cmd -Yes` | Install or update without asking |
| `update.cmd -Versions 2026` | Only the named Revit versions |

### Publishing a release

The updater installs from the GitHub releases, not from `main`. To publish a release, push a `v<version>` tag, for example `git tag v0.2.0` and `git push origin v0.2.0`. The workflow then builds all six versions, tests the updater and publishes the release with one zip per Revit version and the updater zip. The tag name is the version the updater compares with the installed `MepResizer.version.txt`, so an installation is offered the update when the two differ.

## Using the add-in

### 1. Rule Sets

**MEP Resizer > Rule Sets** opens the editor. Rule sets are stored per user in `%APPDATA%\MepResizer\settings.xml`.

A new installation starts with five rule sets. **Generic** is preselected; it has no system filter, so every connected pipe is sized. Chilled water, Hot water, Condenser water and Domestic water follow, each restricted to pipes whose system name contains its filter text. All of them are meant to be edited.

| Rule | Meaning |
| --- | --- |
| Maximum velocity | Required. The pipe is sized so the mean velocity stays below it. |
| Minimum velocity | Optional and soft: if it cannot be met without breaking a maximum, the maximum wins and the pipe is flagged. |
| Maximum head loss per metre | Optional. Pressure drop per metre of pipe. |
| Maximum total head loss | Optional. Pressure drop from the equipment to each end of the run: pipe friction plus the loss of every fitting and valve on the way. Pipes are increased, largest loss first, until the run complies. If no size can meet it, the run is reported and its pipes keep the size the other limits ask for. |
| Allowance for items without loss data | Percentage added to the pipe friction of a run, but only when the run contains a fitting or valve without loss data. |
| Use typical loss coefficients | For fittings and valves whose family defines no K or Cv, use a typical K taken from the family or type name (for example a gate valve: 0.2). When this is off, such items count as "no loss data" and the allowance applies. |
| Keep the current size when it already satisfies every limit | Otherwise every pipe is reduced to the smallest compliant size. |
| Pipes on a loop | Size for the largest adjacent flow, or leave unchanged. |
| Fluid | Water at a temperature, or a custom density and viscosity. |
| Friction model | Hazen-Williams with a C value, or Darcy-Weisbach with a roughness. |
| System / pipe type name contains | Restricts the rule set to matching pipes. |
| Use the built-in size table when the pipe type has none | Falls back to a metric steel Schedule 40 table. |

Every rule set also carries the duct rules, at the bottom of its form.

| Duct rule | Meaning |
| --- | --- |
| Sizing method | Equal friction (default) or constant velocity. |
| Target air velocity | The air speed constant velocity aims for. Default 6 m/s. |
| Target pressure loss per metre | The friction equal friction aims for. Default 1 Pa/m. |
| Aspect ratio of rectangular ducts | 1:1, 2:1 (default), 3:1 or 4:1. |
| Air density, Air dynamic viscosity | Default 1.204 kg/m3 and 0.0000181 Pa.s (dry air at 20 degrees Celsius). |
| Duct roughness | Default 0.09 mm (galvanised steel). |
| Keep the current size when it already meets the target | Otherwise both methods bring every duct to the target. |

The **General** tab holds the unit system (SI or Imperial), the flow unit, the name of the family's flow parameter, whether to follow the whole connected run or only the pipes or ducts attached directly to the equipment, and whether to write the shared parameters. The defaults are SI with L/s and the whole connected run.

### 2. Size Pipes

1. Select one or more family instances with piping connectors (or pick them when prompted).
2. In **Step 1**, enter a flow for each connected equipment connector. Revit-calculated connector flows are prefilled when available; every connector value is editable.
3. Enter the required demand for each **open, uncapped pipe end**. Use **Show in Revit** or focus its field to select and zoom to the pipe ending there. A cap connected to the pipe is not shown as a demand.
4. Choose a rule set and press **Calculate (Step 2)**.
5. The **Pipes** tab shows every pipe: length, design flow, current size, proposed size, velocity, head loss and status. Pipes that can be resized are ticked. Flexible pipes are followed and reported, but never resized.
6. The **Fittings and valves** tab lists every inline item on the runs, with its current connector sizes, the sizes they must take, any type it will switch to, its pressure loss and its status. An item is ticked only when a pipe it sits between is ticked.
7. The **Pressure loss** tab is the pressure loss report: every run from the equipment to an end, item by item, with the total and the limit.
8. **Apply sizes (Step 3)** resizes the ticked pipes, switches size-coded fittings and valves to their new type, resizes the connectors of connector-driven items, and writes the shared parameters. The source and stub-out flow inputs are only used for this sizing run. **Export CSV...** saves the report (pipes, fittings, run totals and run items).

### 3. Size Ducts

1. Select one or more family instances with HVAC connectors (an air handling unit, a fan, a roof top unit) or pick them when prompted.
2. In **Step 1**, enter a flow for each connected equipment connector. Revit-calculated connector flows are prefilled when available and can be overridden for this run.
3. Choose a rule set, the duct method and the aspect ratio, and press **Calculate (Step 2)**. The method and the aspect ratio chosen here apply to this run only; the values stored in the rule set are not changed.
4. The **Ducts** tab shows every duct: length, design flow, current size, proposed size, air velocity, pressure loss per metre and status. Ducts that can be resized are ticked. Flexible ducts are followed and reported, but never resized.
5. The **Fittings, dampers and terminals** tab lists every duct fitting, damper and air terminal on the runs, with the size it must take, the type it will switch to, its pressure loss and its status.
6. The **Pressure loss** tab is the pressure loss report: every run from the equipment to an end, item by item.
7. **Apply sizes (Step 3)** sets the size of the ticked ducts, switches the ticked items to their new type, and writes the shared parameters. Flow input values are only used for this sizing run. **Export CSV...** saves the report.

#### How a duct is sized

* **Equal friction** (the default) takes the smallest size whose pressure loss per metre is at or below the target. **Constant velocity** takes the smallest size whose air speed is at or below the target.
* The pressure loss is the Darcy-Weisbach equation with the Colebrook-White friction factor on the hydraulic diameter of the cross-section, using the air density, air viscosity and roughness of the rule set.
* Sizes come from the project's duct size table (Mechanical Settings, Duct Settings). A round duct takes a diameter from the table. A rectangular or oval duct is built from two side lengths of the table with the chosen aspect ratio.
* When the table has no size with the chosen aspect ratio that meets the target, the nearest flatter size is used, then the nearest less flat one. The duct is flagged **Aspect ratio adjusted** and the note gives the size and ratio used.
* When even the largest size exceeds the target, the duct is flagged **Limits exceeded**.
* Both methods bring every duct to the target, so a duct that is larger than it needs to be is reduced. Turn on "Keep the current size when it already meets the target" to leave such ducts alone.

#### Flow, fittings, dampers and air terminals

The flow in each duct is determined exactly as for pipes: the ductwork is followed from each connector of the equipment through ducts, fittings and dampers, and stops at air terminals, other equipment or open ends. An air terminal with a single duct connection ends its run with its own flow (read from its connectors or its flow parameter), and is also listed with the items that follow their duct.

* Each duct fitting, damper and air terminal follows the ducts it connects. When the ducts change size, the item is switched to the type of the same family whose HVAC connectors have the new size.
* The size of a type is read from temporary instances of the family's types, as for pipe fittings. When a family cannot be placed that way, the size is predicted from the names of its types (`600x400`, `Ø400`, `400 mm`, `16`), calibrated on the item as it is now; the proposal is then marked as not verified and checked after the type change.
* The pressure loss comes from the loss coefficient defined on the item's connectors. When there is none, a typical coefficient is used if the rule set allows it (for example a damper: 0.2); otherwise the item is reported as having no loss data and the run gets the allowance.
* An item between ducts of different sizes (a transition) is left unchanged and listed.
* After a type change the add-in checks the connectors of the item. If the new type does not have the expected size, the original type is restored and the item is reported.

### Fittings and valves

Each fitting and inline accessory on a run follows the pipes it connects. Revit pipe families use two different size models, and the add-in handles both:

* **Connector-driven fittings** (most stock elbows, tees, reducers and accessories) have one family type and carry a diameter on each connector. The add-in reads every connector, follows the pipe on that side, and on Apply sets each round connector to the nominal diameter of that pipe's selected size. A reducer or transition can therefore have different sizes on its two sides; it is no longer reported as "Size unknown" just because its connectors differ. The family type is not changed.
* Revit's `Connector.Radius` setter only works when the connector is mapped to a writable instance parameter in the family definition. The add-in therefore tries the connector directly, then resolves the family parameter associated with `CONNECTOR_DIAMETER` or `CONNECTOR_RADIUS` through `MEPFamilyConnectorInfo` and writes that parameter, then tries a mixture of both routes. It re-reads the connectors after regeneration, so a stale connector object cannot produce a false failure. If one family parameter drives several ports that need different sizes, or writing it would resize another connector or a connected pipe, the item is rolled back and reported instead of being left mismatched.
* **Size-coded families** (for example a valve with `DN50`, `DN80` types) are switched to the type whose connectors have the required size. The size of a type is read from temporary instances of the family's types; when that is not possible, it is predicted from the size parameters and the names of its types (`DN80`, `80 mm`, `3"`, `80`), calibrated on the item as it is now. Such a proposal is marked as not verified.
* Fitting connector targets follow the nominal diameter of the connected pipe (Revit's pipe `Diameter` parameter and the segment size table). When a pipe's nominal diameter is not known, the connector diameter read from the model is used instead.
* The pressure loss comes from the K or Cv coefficient of the family (connector, instance or type). When the family defines none, a typical coefficient is used if the rule set allows it; otherwise the item is reported as having no loss data and the run gets the allowance. A loss table or a specific loss defined by a family is not evaluated.
* An item between pipes of different sizes is left unchanged only when its family needs a type change or its connectors cannot be resized. Otherwise each connector follows the pipe on its own side. A size-coded 90-degree elbow follows the downstream pipe; Revit places a reducer on the upstream side where the sizes differ.
* An item whose size-coded family has no type of the new size is listed as "No type for the new size" and left unchanged.
* After a type change the add-in checks the connectors of the item. If the new type does not have the expected size, the original type is restored and the item is reported. After a connector resize every changed connector is re-read in a subtransaction; if one cannot be set, the whole item is rolled back. The direct-radius, associated-parameter and mixed attempts are each isolated in their own subtransaction.
* The add-in does not move or reconnect anything itself. It only changes pipe/duct sizes, size-coded family types, and the diameters of connector-driven piping fittings and accessories.

### Where the equipment flow comes from

* The dialog lists each connected inlet or outlet connector separately. When Revit has calculated a connector flow, that magnitude is prefilled; type over it to override it for this run.
* If a connector has no calculated flow and only one connector is connected, a known equipment-level flow (read using the general flow-parameter setting or Revit's calculated equipment flow) can be used as its initial value. For multiple connectors, the add-in does not guess how a total flow should be split: enter each connector flow.
* Inlet and outlet magnitudes are kept separate. For an equipment total, the larger of the inlet and outlet sums is used rather than counting the same duty twice.
* These source inputs and open pipe stub-out demands are used for sizing only; **Apply** does not write them into family parameters.

### How the flow in each pipe is determined

The pipework is followed from each connector of the equipment through pipes, fittings and inline accessories, and stops at other equipment or at an open pipe end.

* Each equipment connector carries its own entered or Revit-calculated flow; supply and return sides stay independent.
* An unconnected connector on a pipe or flex pipe is an open stub-out. Its required flow is entered in Step 1 and counted as a downstream demand. A connected end cap is not presented as a demand.
* When all downstream terminal demands are known and include entered open stub-out demands, those demands are authoritative: a tenant branch is sized for that tenant's demand, and each upstream header is sized for the sum of the entered demands beyond it. The equipment source flow does not override them.
* When there are no known stub-out demands downstream, the solver uses known equipment flows and upstream balance; if neither side is known, the equipment flow is assumed and reported.
* Pipes on a loop cannot be resolved this way and are sized for the largest adjacent flow, or left alone.
* When both sides are known and disagree by more than 1 % in a run without downstream stub-out demands, the larger value is used and the pipe is reported.
* For several independent outlet runs, known connector flows size their own runs. When one or more connector flows are unavailable, the engine warns and assumes the overall equipment flow for those runs.

### Shared parameters

On **Apply**, the add-in creates three shared parameters in the group **MEP Resizer** and binds them as instance parameters to the Pipes and Flex Pipes categories:

| Parameter | Type | Value |
| --- | --- | --- |
| Design Flow | Flow | Design flow the pipe was sized for |
| Velocity | Piping velocity | Mean velocity in the pipe |
| Head Loss | Piping pressure | Pressure drop along the pipe |

For ducts it creates three more, bound to the Ducts and Flex Ducts categories:

| Parameter | Type | Value |
| --- | --- | --- |
| Design Air Flow | Air flow | Design air flow the duct was sized for |
| Air Velocity | HVAC velocity | Mean air velocity in the duct |
| Air Pressure Loss | HVAC pressure | Pressure drop along the duct |

The add-in keeps its definitions in its own shared parameter file at `%APPDATA%\MepResizer\MepResizerSharedParameters.txt`, written as a UTF-16 tab-delimited Revit database. It temporarily points Revit at that file and restores the model's previous shared parameter setting afterwards, so an invalid, locked or network-based project shared parameter file cannot stop the sizing results from being applied. Existing bindings are left alone, except that the pipe and duct categories are added when they are missing. Pipes and ducts that were not resized record the values of their current size.

## Project layout

```
src/MepResizer.Core/          Revit-independent engine (netstandard2.0)
    Hydraulics/               water and air properties, Hazen-Williams, Darcy-Weisbach, pipe and duct sizes, fitting losses
    Rules/                    units, rule sets (pipes and ducts), settings file
    Network/                  pipe and duct network graph and flow solver
    Sizing/                   pipe and duct sizing engines, report, CSV export
src/MepResizer.Revit/         the add-in
    Revit/                    model access: network builder, flow reader, fitting types and losses, duct size table, shared parameters
    Commands/                 Size Pipes, Size Ducts, Rule Sets
    UI/                       WPF dialogs
tests/MepResizer.Core.Tests/  tests for the engine
msbuild/RevitVersions.props   version to framework and reference-assembly mapping
Directory.Build.props         configuration to Revit version mapping
update.cmd, MepResizerUpdate.ps1   the updater: installs and updates from the GitHub releases
tools/package.ps1             packs the build of one Revit version into a zip
.github/workflows/release.yml tests, builds, packs and publishes the releases
```

## Tests

```powershell
dotnet run --project tests/MepResizer.Core.Tests
```

The tests need no test framework package; they cover the hydraulics against reference values, the duct calculations, the unit conversions, the settings round trip, the flow solver and the pipe and duct sizing engines.

## Verification status

* The engine is covered by 199 tests, 57 of them for ducts. They run on every build in GitHub Actions.
* Every pull request, and every push to `main` or a `v*` tag, is built with MSBuild on Windows for all six Revit versions (2022 to 2027) and packed into a zip.
* The updater is tested on Windows against a local stand-in for the GitHub API, with PowerShell 7 and with Windows PowerShell 5.1: install, nothing to do, decline, accept, and replacing itself with a newer updater.
* The add-in has been run inside Revit on a live model: pipe resizing, shared-parameter writes and five connector-driven fitting resizes succeeded. Two stock fittings whose connector sizes are driven by family parameters rejected a direct `Connector.Radius` write; the associated-parameter fallback above still needs live-model validation. Connector-flow defaults, open-end detection and selection highlighting also still need live-model validation, as do fitting sizes read from temporary instances and fitting type changes. Always try it on a copy of a model first.
* Duct sizing was written against the Revit API documentation, not against a live model. In particular, the assumption that the rectangular duct size table lists side lengths that can be combined freely, and that setting the width and height parameters resizes a rectangular duct, still has to be confirmed in a model with ducts.
