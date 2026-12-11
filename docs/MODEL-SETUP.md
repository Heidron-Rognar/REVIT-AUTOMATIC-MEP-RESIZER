# Setting up a model and a family for MEP Resizer

The add-in does not build anything. It reads what is already in the model and changes three
things: the size of pipes and ducts, the type of the fittings, valves, dampers and air
terminals that sit on the runs, and the shared parameters it writes to record the result
(plus the equipment's flow parameter, but only if you edited the flow and the parameter is
writable). Everything else — the equipment family, its connectors, the flow, the size
tables, the systems — has to exist and has to be built the way this page describes.

This is the "start from a custom family" path: build one equipment family, one small test
network, prove the add-in on it, and then use the same recipe for the families you really
use.

---

## 0. The three things the add-in needs, and what it never does

| # | Requirement | Where the add-in checks it |
| --- | --- | --- |
| 1 | **The equipment is a family instance with at least one physical connector of the discipline** — a Pipe connector for **Size Pipes**, a Duct connector for **Size Ducts**. Logical connectors do not count. | The selection filter refuses anything else, so you cannot even pick it. |
| 2 | **Pipes or ducts are physically connected to those connectors.** The run is followed from `Connector.AllRefs` outward. A nozzle with nothing snapped to it is never reached. | `NetworkBuilder` |
| 3 | **A flow value.** Either a parameter on the family that you name in the options, the flow Revit calculates on the connected connectors, or a number typed into the dialog. | `FlowReader` |

What it never does:

* It does not create pipes, ducts, systems, fittings or sizes.
* It does not resize the **equipment's own connectors**. Only pipes, ducts and fitting
  *types* change.
* It does not move, stretch or reconnect anything itself. A pipe that grows keeps the same
  centre line and endpoints. (Revit's own behaviour after a diameter change — moving or
  breaking connected fittings — is Revit, not the add-in; check the run after Apply.)
* It does not write into instance size parameters of fittings. It switches the **type**.
  See section 3 — this is the point most custom families get wrong.

---

## 1. The equipment family

### 1.1 Category

Any of these can be the starting equipment, because the add-in only asks for a family
instance with a connector of the right discipline:

* **Mechanical Equipment** — the normal choice for chillers, boilers, pumps, AHUs, fans,
  fan coils, VAV boxes.
* Any other family instance with a connector (it is treated as equipment when it is not a
  fitting, accessory or air terminal category).

The category also decides how the add-in classifies every *other* element it meets:

| Category | Treated as |
| --- | --- |
| Pipe Fitting / Duct Fitting | pass-through item, can be switched to another type |
| Pipe Accessory / Duct Accessory | pass-through item (valve, damper, strainer), can be switched to another type |
| Air Terminal | pass-through item **and** the end of the run; also switched to another type |
| Anything else with connectors | **equipment**: the run stops there |

So a damper modelled as Mechanical Equipment will silently end the run; a strainer
modelled as Mechanical Equipment will never be resized. The category is not decoration.

### 1.2 Connectors

Place the connectors on the nozzles, then set these properties for each one:

| Property | What to set | Why it matters |
| --- | --- | --- |
| **System Classification** | Hydronic Supply / Hydronic Return for water, Supply Air / Return Air / Exhaust Air for ducts, or **Global** if the family must work on any system | The classification must match the system type of the pipe or duct, or nothing will connect and no system name will be readable. |
| **Flow Configuration** | **Preset** for a piece of terminal equipment whose design flow you know (fan coil, chiller, AHU, air terminal). **Calculated** only if you really let Revit add up the downstream terminals. | The add-in reads `Connector.Flow`, which is only non-zero for a Preset connector with a value, or a Calculated connector in a completed, closed system. |
| **Flow Direction** | **Out** on the supply connection, **In** on the return | The flow solver uses it to tell a supply branch from a return branch. Bidirectional is treated as a supply. |
| **Loss Method** | Not used for equipment | The equipment's own loss is not part of the add-in's report; only items *on* the run are. |
| **Dimensions → Diameter / Radius** | Associate it to a family parameter, e.g. **Nominal Diameter** | This lets each type have its own spout size. See 1.4. |
| **Flow** (Preset only) | Associate it to a family parameter, e.g. **Design Flow** | This is how Revit gets the flow. If you would rather have the add-in read the parameter directly, see 1.3, path A. |

Two practical notes from the Revit API:

* The little arrow on a connector (its Z direction) is **not** the flow direction. It only
  says which way the pipe or duct comes in.
* The round connector dimension can be shown as **Radius** or **Diameter** in the family
  editor (Family Category and Parameters → Round Connector Dimension). The add-in reads the
  radius and doubles it, so either setting is fine; the value must be the **nominal**
  diameter of the nozzle.

### 1.3 The flow: pick one of three paths

**Path A — a parameter on the family (recommended for a first setup).**
In the family, add a parameter:

* Name: `Design Flow` (or any name you like)
* Type of Parameter: **Flow** (Discipline: Common) — not a plain number, so Revit keeps the
  units right
* Instance or Type: **Instance** if you want a value typed in the dialog to be saved back
  into the family on Apply; Type is fine if the value is fixed per type.

Then in **MEP Resizer → Rule Sets → General**, set **Flow parameter of the family** to that
exact name. The add-in reads the parameter from the instance first, then from the type. It
does not need any Revit system calculation, a closed system or a set of terminals to know
the flow — this is the shortest path to a working first run.

Caveat: this setting is global for all selected items, pipes and ducts alike. If your
chiller calls it `Design Flow` and your AHU calls it `Air Flow`, either give them both the
same name or use path B.

**Path B — the flow Revit calculates on the connectors.**
Leave the parameter name empty. The add-in takes the sum of the connected `Out` connector
flows, or of the connected `In` connector flows, whichever is larger; if both are zero it
takes the largest single connected connector flow. Then, as a last resort, it takes the
first positive flow-type parameter it finds on the instance. For the connector flow to be
non-zero:

* the connector must be **Preset** with a value (normally associated to a family parameter), or
* it must be **Calculated** *and* the system must be complete and closed, so Revit has
  something to add up. A Calculated connector on a pipe that ends in mid-air has a flow of
  zero, and the dialog will say `No flow value was found`.

**Path C — type the flow.**
This always works, whatever the family looks like: the dialog shows the flow it found (or
zero) and you overwrite it. The value is used for the run; it is only written back to the
model when it came from a writable *instance* parameter (path A with an instance
parameter). Type it in the flow unit chosen in the options (L/s by default).

### 1.4 Connector size per type

The add-in sizes pipes and ducts from a size table (section 2), and it leaves the equipment
spout alone. If the spout is fixed at DN50 and the run is sized to DN80, the model will
need a transition or a different equipment type — so make the spout follow the type:

1. Add a parameter `Nominal Diameter`, type **Pipe Size** (or Length), **Type** parameter.
2. Select the connector, click the associate button next to **Diameter**/**Radius**, choose
   `Nominal Diameter`.
3. In Family Types, create one type per size and give each one its diameter.
4. In the project, pick the type whose spout matches the run, or accept a transition.

The same applies to ducts with `Width`/`Height` on rectangular connectors.

### 1.5 A minimal equipment family, step by step

1. File → New → Family → **Mechanical Equipment** template.
2. Draw the body (a box is enough) and two nozzles, or one nozzle if you will test a
   single-sided run.
3. Create → Connector → **Pipe Connector** on the face of each nozzle.
4. Select a connector and set: System Classification = Hydronic Supply, Flow Configuration =
   Preset, Flow Direction = Out, Loss Method = Not Defined, Diameter ← `Nominal
   Diameter`, Flow ← `Design Flow`.
5. Repeat for the second connector with Hydronic Return / Flow Direction = In.
6. Family Types: add `Nominal Diameter` (Pipe Size, Type) and `Design Flow` (Flow,
   Instance). Create types `DN50` and `DN80` with values.
7. Load into the project and place the DN50 type.
8. In the project, draw a pipe from the supply connector (snap to it, so it is connected),
   give it a length of a few metres, and leave the far end open.
9. Same for the return if you want to test both sides — but see section 4 about loops: for
   the first test, only connect one side.

---

## 2. Project settings: sizes and systems

The add-in never invents a size. It picks from the project's tables.

### 2.1 Pipes

Mechanical Settings → **Pipe Settings → Segments and Sizes**:

* The pipe type used on the run needs at least one **segment** in its Routing Preferences,
  and that segment needs sizes.
* A size is used for sizing when **Used in Sizing** is ticked. If no size in the table is
  ticked, the add-in offers all of them rather than nothing.
* The **nominal** diameter is the value written back into the pipe. The **inside** diameter
  is what the hydraulics use, so a correct inside diameter per size gives correct velocity
  and head loss.
* If the pipe type has no segment at all, the add-in falls back to a built-in metric steel
  Schedule 40 table (if "Use the built-in size table when the pipe type has none" is on,
  which it is by default). Applying one of those sizes to a pipe type whose table does not
  contain it is exactly the case that produces
  `the diameter could not be set ... The size may not be in the size table of the pipe type.`

So for a custom pipe type: give it a segment, give the segment sizes, tick Used in Sizing.

### 2.2 Ducts

Mechanical Settings → **Duct Settings**:

* **Round**, **Rectangular** and **Oval** each have their own list. Add the sizes you
  actually buy and tick **Used in Sizing**.
* A rectangular or oval duct is built from **two side lengths of the list**, so a
  `600 x 400` needs both `600` and `400` in the list. The aspect-ratio rule in the dialog
  then decides which pair is used.
* A size that is not in the list cannot be applied, and Apply reports
  `the size could not be set ... The size may not be in the duct size table`.
* The air density and viscosity in Mechanical Settings are **not** used: the rule set has
  its own values (1.204 kg/m3 and 0.0000181 Pa·s by default). Change them in the rule set if
  your site conditions differ.

Revit version note: the rectangular duct table lists single values that can be combined
freely — that is how the add-in reads it. If your template's table looks odd in the
results, this is the part to check first (it is also listed as unverified in the README).

### 2.3 Systems

* Pipes and ducts take their **system name** from the system type (`Chilled Water`,
  `Supply Air`, …). The preview rule sets filter on that name, so a pipe whose system type
  is not named `Chilled ...` is simply excluded from the "Chilled water" rule set — with
  the note `Excluded by the rule set filters.`
* For a first test use the **Generic** rule set. It has an empty system filter and sizes
  everything.
* The add-in does not need the system to be "calculated" or closed to size the pipes — it
  needs a flow (section 1.3) and connected curves.

---

## 3. The families the add-in switches: fittings, valves, dampers, air terminals

When a pipe or duct changes size, every inline item on the run is switched to the type of
the same family that has the new size. For that to work, the families must be built so the
type *is* the size.

### 3.1 One type per size, and the size must be a TYPE property

This is the single most common reason a custom family "does not work":

* If the connector diameter is associated to a **type** parameter (and each type sets it),
  every type has its own connector size. The add-in creates a temporary instance of each
  type in a rolled-back transaction, measures the connectors, and knows exactly which type
  fits which pipe. Nothing is left in the model.
* If the connector diameter is associated to an **instance** parameter, all types look the
  same. The add-in falls back to guessing from the type names, and often reports
  `The family has no type for the new size.` — even though a type of that size exists.

Rule: in a fitting, valve, damper or terminal family, the size parameter that drives the
connectors is a **type** parameter. Instance size overrides in the project defeat the
purpose.

### 3.2 Naming the types

Type names are the fallback when the types cannot be placed (face-based families, some
content). The parser understands:

| Discipline | Recognised in a type name |
| --- | --- |
| Pipes | `DN80`, `80 mm`, `8 cm`, `3"`, `1-1/2"`, `3/4 in`, `80A`, bare `80` |
| Ducts | `600x400`, `600 x 400 mm`, `24x12"`, `Ø400`, `dia. 400 mm`, `400 mm`, bare `600x400` / `400` |

A bare number needs a scale; the add-in calibrates it on the item as it is now (millimetres
or inches). Name the types the way your pipes and ducts are actually sized and the fallback
will behave; name them `Standard`, `Small`, `Large` and it cannot.

### 3.3 The size must equal the pipe's nominal diameter / the duct's size

* The target for a pipe item is the pipe's **nominal** diameter. Build the connector from
  the same nominal value (not the outside diameter, not the inside diameter).
* Matching tolerance is **2 %**. Discrete nominal sizes match exactly; a valve built at
  76.2 mm (3") next to a DN80 pipe will not match, even though both are "80-ish".
* Duct items must match the duct's width and height (or diameter) exactly, within 2 %.

### 3.4 Loss data

The pressure-loss report needs a K or Cv per item.

**Pipes and valves**

* Set the connector's **Loss Method = K Coefficient** and enter the K on the connector.
  This is the most direct route: the add-in reads `Connector.AssignedKCoefficient`.
* Failing that it reads the instance's **K Coefficient** parameter, then the type's, then a
  **Cv Coefficient** on valves.
* `K Coefficient from Table` and **Specific Loss** are *not* evaluated. If typical values
  are allowed in the rule set, a typical K is used and the item is marked
  `Family loss method not evaluated`; otherwise it gets no loss and the run gets the
  allowance.

**Duct fittings, dampers and terminals**

* Set the connector's **Loss Method = Coefficient** and enter the coefficient. The add-in
  reads `Connector.AssignedDuctLossMethod` and `AssignedLossCoefficient`.
* ASHRAE tables and Specific Loss are not read; same handling as above.

**Typical values** (when the family has none) are matched in English from the family and
type names: ball / gate / globe / butterfly / check / plug / diaphragm valve, strainer,
elbow, tee, cross, reducer, union, coupling, flange, damper, transition, silencer,
attenuator. `M_Pipe GateValve - DN50` is recognised as a gate valve; `V1` is not.

**Allowance.** Items with no loss data do not count as zero: the rule set's allowance (20 %
by default) is added to the pipe friction of a run, and only for runs that contain such an
item.

### 3.5 Limits of the probing

* Up to **120 types per family** are probed. Above that the sizes are predicted from the
  type names.
* If a family cannot be instantiated in the project (some face-based content), the same
  prediction is used and the proposal is marked as not verified; after the type change the
  connectors are checked and the original type is restored if they do not fit.

---

## 4. Layout rules the traversal expects

The pipework is treated as a tree walked outward from each equipment connector.

* **Open ends and terminals.** A run ends at another piece of equipment, at an air terminal
  with a single duct connection, or at an unconnected end. An open end on its own does not
  stop the sizing: a pipe whose far side has no flow data is sized for the full equipment
  flow, and the report warns `N pipe(s) have no flow data on either side and were sized for
  the full equipment flow.` That is safe but conservative; if you want branch flows, give
  the terminals a Preset flow (air terminals, fan coils) so the solver can add them up.
  (Open ends only produce a separate warning when nothing on either side of a pipe carries
  flow at all.)
* **Loops.** If the supply and the return of the same equipment are connected into one
  circuit, that circuit is a loop. The flow split cannot be known, so every pipe in it is
  sized for the largest adjacent flow and the report says `part of a loop`. The rule set's
  **Pipes on a loop** setting then decides: size for the largest adjacent flow (default) or
  leave them unchanged. For a first test, connect one side only; a pump or chiller with
  supply and return both wired up will exercise this path immediately.
* **Several outlets.** If the equipment has several feeding connectors, the split is
  unknown and each run is sized for the full equipment flow —
  `The equipment feeds N separate runs ...`.
* **Flex pipes and flex ducts** are followed and reported, but never resized
  (`Recommendation only`). Resize them by hand or flex last.
* **Fittings between different sizes.** A reducer, or any item between two pipes that end up
  at different sizes, is left alone and listed as `Connects different sizes`. That is
  correct behaviour, not a failure.
* **Directly connected mode.** If you only want the pipes bolted to the equipment, set
  *Runs to size* to "Only the pipes or ducts attached directly to the equipment". The far
  ends are then treated as the run ends.

---

## 5. Add-in settings for the first run

**MEP Resizer → Rule Sets**

*General tab*

| Setting | First-run value | Note |
| --- | --- | --- |
| Unit system | Whatever the model uses | Affects display only |
| Flow unit | L/s (or gpm) | The dialog's flow boxes are in this unit |
| Flow parameter of the family | `Design Flow`, or empty | Section 1.3. Empty = connector flow |
| Runs to size | Whole connected run | Switch to directly connected for a quick check |
| Write shared parameters | On (default) | Creates the six parameters on Apply |

*Rule sets tab*

* Pick **Generic** for the first test: no system filter, 2.0 m/s, 250 Pa/m, Hazen-Williams
  C 120.
* Pipes: **Keep the current size when it already satisfies every limit** is **on** by
  default. If you draw a pipe that is already big enough, nothing will change and that is
  correct. Either start deliberately small or turn the option off.
* Ducts: keep-current is **off** by default, so every duct is brought to the target. The
  method and aspect ratio can also be changed per run in the dialog without editing the
  rule set.

Settings are per user, in `%APPDATA%\MepResizer\settings.xml`, shared by all Revit
versions. Rule sets can be duplicated for each family library and copied between machines.

---

## 6. Smoke test: ten minutes, one pipe

1. Build the family from section 1.5 (DN50 type, `Design Flow` 5 L/s).
2. Load it, place it, draw a DN50 pipe from the supply connector — 2 m is plenty — and leave
   the far end open. Do not connect the return. Use a pipe type whose table (segment) holds
   DN80 as well: sizing can use the built-in fallback table, but **Apply** can only set a
   diameter the pipe type itself allows.
3. Rule Sets → General → Flow parameter = `Design Flow`. OK.
4. Select the equipment, run **Size Pipes**. The dialog should show the flow 5 L/s from
   `Parameter "Design Flow"` and `1 pipe(s) attached`.
5. Rule set **Generic**, press **Calculate**.
   A DN50 pipe at 5 L/s runs at about 2.3 m/s in steel Schedule 40, above the 2.0 m/s limit,
   so the proposal should be a larger size with the velocity under 2 m/s — roughly DN80 at
   250 Pa/m. If you get that, the model and the add-in agree.
6. **Apply**. The pipe resizes; the message box reports 1 pipe resized and one set of shared
   parameters written. Check **Manage → Project Parameters** for `Design Flow`, `Velocity`
   and `Head Loss` (group MEP Resizer) bound to Pipes.
7. Now add a valve between two pipes and repeat: the valve type should switch to the size of
   the new pipe, provided section 3 was followed.

For ducts, the same recipe with a Duct connector, a supply duct, and the project's
rectangular or round table.

---

## 7. Troubleshooting: message → cause → fix

Messages below are the ones the dialog and the report actually print.

| What you see | What it means | Fix |
| --- | --- | --- |
| You cannot pick the equipment (nothing highlights) | It has no physical connector of the discipline | Add a Pipe or Duct connector; logical connectors do not count |
| `no flow was entered, so its pipework was not sized.` | The flow box is 0 and none was read | Type the flow, or set the family parameter (1.3) |
| `Parameter "X" was not found` in the flow column | The name in General options is not on the instance or its type | Spell it exactly, make it a real parameter (not a report parameter), or clear the setting |
| `No flow value was found` | No flow parameter, and the connectors are Preset-with-0 or Calculated in an incomplete system | Path A or C from 1.3 |
| `no connected pipework was found.` | Nothing is snapped to the connectors | Draw or connect the pipes to the nozzle |
| `Excluded by the rule set filters.` | The pipe's system type name does not contain the filter text (`Chilled`, `Hot Water`, …) | Use Generic, or fix the system type name / filter |
| `No size table is available for this pipe type.` | The pipe type has no segment in its routing preferences and the fallback is off | Add a segment with sizes, or turn the fallback on |
| `No duct size table is available for this duct type.` | The project has no sizes for that duct shape | Add sizes in Mechanical Settings → Duct Settings |
| `Even the largest available size exceeds a limit.` | The flow is too big for the top of the table | Add bigger sizes, or relax the limit |
| `the diameter could not be set to X ...` on Apply | The value is not in the pipe type's table, or the parameter is read-only | Use a size from the table; check the pipe type |
| `the size could not be set ... duct size table` | Same, for ducts, or the duct is locked | Add the size, unlock the duct |
| `The family has no type for the new size.` | No type has connectors of the target size; often the size is an *instance* parameter | Make the size a type parameter, one type per size (3.1) |
| `The size of the type could not be read from the model; ...` | Probing failed and the name had no size in it | Name types with the size, or make them placeable |
| `Connects different sizes` | A reducer or a mixed-size item | Expected; leave it or correct the layout |
| `No loss data` / `Family loss method not evaluated` | The family has no K/Cv the add-in can read | Set Loss Method = K Coefficient / Coefficient on the connector (3.4) |
| `part of a loop` | Supply and return form a closed circuit | Expected; decide with the loop rule |
| `The shared parameters were not created: ...` | The project's shared parameter file is missing, read-only or locked | Check Manage → Shared Parameters; close other sessions |
| The fitting switches but the size looks wrong | Type matched by a name guess rather than measurement | Make the type's connector size a type parameter (3.1) |

---

## 8. Known limits, so you do not blame the family

* The add-in has not been run inside Revit by its author (see the README): the fitting size
  probing and type change are compiled but unexercised, and the rectangular duct table
  assumption is unconfirmed. Always try it on a copy of the model.
* Equipment connectors, instance size parameters and geometry are never changed.
* Only the type of a fitting changes; the add-in never edits a type, never loads families
  and never adds missing sizes.
* If the equipment's spout is smaller than the sized pipe, plan for a transition or an
  equipment type that matches.
* Shared parameters are written for every pipe or duct in the report that carries flow, not
  only the ones that were resized (those get the values of their current size). If the
  project has an office shared-parameter file set, the definitions are added to it; whatever
  is already selected is restored afterwards.
* After a type change every fitting is re-checked against the new pipe or duct size, and the
  original type is restored if it does not fit — so a wrong proposal cannot stay in the
  model, but it will be reported and left unchanged.

---

## 9. Checklist

* [ ] Equipment family: connector of the right discipline, System Classification set,
      Flow Configuration Preset (or a parameter read by name), Flow Direction Out/In.
* [ ] Connector diameter driven by a **type** parameter; one type per size.
* [ ] Flow parameter (`Design Flow`, type Flow) — or plan to type the value.
* [ ] Pipe type with a segment and sizes; duct sizes in Mechanical Settings, Used in Sizing.
* [ ] Systems named so the rule set filter matches (or use Generic).
* [ ] Fitting, valve, damper and terminal families: type = size, K or Cv set.
* [ ] First test: one open-ended run, no return loop, Generic rule set.
