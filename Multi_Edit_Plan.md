# Multi-object edit — implementation plan

Select several items of the same type in the model tree, press Edit, change some properties in one form, and
apply that change to all of them as **one** recorded command (one undo step, one `.pmh` frame, one Python journal
block). The motivating case: several reference points made from picked points lost their geometry and should all be
switched to "Created from: Coordinates" at once, each keeping its own X/Y/Z.

Read `CLAUDE.md` and `AGENTS.md` first. Everything below was checked against the source on 2026-12-01; line numbers
drift, so search by name.

## Principles

1. **Template plus touched properties.** The form edits a clone of the first selected item (the *template*) with
   all its normal logic. The form records which top-level properties the user changed. On Apply, every selected item
   is deep-cloned, wrapped in its own `View*` object, and only the touched properties are copied from the template
   view to it through the property descriptors. Untouched properties keep each item's own value. This is what makes
   "switch to Coordinates, keep own X/Y/Z" work.
2. **Copy through the View setters, not the model fields.** Setters have side effects that must happen for each item
   too, for example `ViewFeReferencePoint.CreatedFrom` calls `SetPropertiesVisibility`. Copy in display order
   (`Id`/`OrderedDisplayName` order) so a "mode" property such as `CreatedFrom` or `RegionType` is set before the
   properties that depend on it.
3. **Clone every copied value.** `EquationString` and other reference types must be cloned per item. The setters store
   the instance they get (`_referencePoint.X.Equation = value`), so sharing one would tie all items together.
4. **One composite command, reusing the existing single-item replace commands.** No per-type batch commands.
5. **Do not use `PropertyGrid.SelectedObjects`.** The merged descriptors break the repo's grid machinery:
   `StandardValuesConverter` needs `context.PropertyDescriptor is CustomPropertyDescriptor` (drop-downs, Yes/No
   booleans, enum display names), `EquationString` has no `Equals` so equal values show blank,
   `PropertyGridMissingValuePainter` and every form's `OnApply` read `SelectedObject`. The template approach keeps
   `SelectedObject` and all of this untouched.
6. **Per-item properties are shown read-only, not hidden.** The user sees what each item has but cannot change it in
   multi mode (see "Read-only properties" below and each phase).

## Phase 0 — framework

### 0.1 Model tree (`UserControls/ModelTree.cs`)

- Add `public event Action<NamedClass[], string[]> EditMultipleEvent;` next to `EditEvent`; step names are parallel
  to the items, as in `DuplicateEvent`.
- `PrepareToolStripItem`: Edit is currently enabled only when `menuFields.Edit == 1`, plus an all-`GeometryPart`
  exception left over from the part colours work. Enable it for more than one node when every selected item has the
  same concrete type and that type is in a supported set the tree is told about (a `HashSet<Type>` property set by
  `FrmMain`, so the tree stays free of model knowledge). Remove or fold in the `GeometryPart` exception; it currently
  enables a menu item whose click does nothing.
- `tsmiEdit_Click`: with one node, keep the current path. With several, collect `(NamedClass)node.Tag` and
  `GetStepNameFromNode(node)` from `GetSelectedNodesIncludingGroupItems()` and raise `EditMultipleEvent`.
  Double-click stays single-item (it returns when `SelectedNodes.Count != 1`); Enter goes through `tsmiEdit_Click`.

### 0.2 FrmMain

- Subscribe `ModelTree_EditMultipleEvent` beside the other tree events.
- Dispatch by type like `ModelTree_EditEvent`, to `EditModelReferencePoints(string[] names)`,
  `EditLoads(string[] stepNames, string[] names)` and so on. Each mirrors its single version (`EditModelReferencePoint`,
  `EditLoad`): same `ItemSetDataEditor.SetForms(...)` setup, then `ShowFormMultiple(form, text, stepNames, names)`.
- `ShowFormMultiple` mirrors `ShowForm` (`CloseAllForms()`, title "Edit 3 reference points", `PrepareFormMultiple`,
  `Show(this)`).
- Main-menu Edit (`tsmiEditLoad_Click` → `SelectOneEntity`) stays single (decided); multi-edit is a tree feature.

### 0.3 Form base (`UserControls/Forms/FrmProperties.cs`)

`UserControls` cannot see `PrePoMax` types, so keep the base generic and put the distribution in PrePoMax:

- `FrmProperties` gets `protected string[] _multiEditStepNames, _multiEditItemNames`,
  `protected bool IsMultiEdit => _multiEditItemNames != null && _multiEditItemNames.Length > 1`, and
  `public void PrepareFormMultiple(string[] stepNames, string[] itemNames)` that stores them and runs the normal
  `PrepareForm(stepNames[0], itemNames[0])`. `PrepareForm(...)` for a single item must clear them.
- Track touched properties in the base value-changed handler: `protected HashSet<string> _touchedPropertyNames`,
  filled from the top-level ancestor of `e.ChangedItem` (walk `GridItem.Parent` up to the item whose parent is a
  category or the root). Copying a whole top-level property also covers expandable sub-properties. Clear it in
  `PrepareForm`.
- Add `IFormBase.PrepareFormMultiple` (`PrePoMax/Forms/IFormBase.cs`) so `ShowFormMultiple` can call it.

### 0.4 Distribution helper (PrePoMax, new file, e.g. `PrePoMax/Forms/MultiEdit/MultiEditPropertyCopier.cs`)

`static void CopyTouchedProperties(object templateView, object targetView, IEnumerable<string> propertyNames)`:

- Get descriptors with `TypeDescriptor.GetProperties(view)` so the per-instance dynamic descriptors are used, and sort
  the touched names by the order the grid shows them (the `Id` attribute; fall back to declaration order).
- For each name, skip it if the target descriptor is missing, not browsable or read-only *after* the earlier copies;
  that is how a property hidden for this item (Z in 2D, a field of another `CreatedFrom`) is skipped.
- Read from the template, deep-clone (`EquationString` copy constructor / `DeepClone()` where available; value types
  and strings as is; ask the implementer to list any other reference types met), set on the target.
- Return the list of skipped names so the form can tell the user ("Z was not applied to RP-3: not shown for it").

`static bool AreValuesEqual(object viewA, object viewB, string name)` compares by the descriptor converter's
`ConvertToInvariantString`, used for the "differs" markers below.

### 0.5 Showing differing values (decided: in the property name)

When the form opens in multi mode, build a View for each selected item, compare every browsable top-level property
with the template, and for each that differs append `" (varies)"` to its display name with
`CustomPropertyDescriptor.SetDisplayName`, and add the per-item values to its description with `SetDescription`
("RP-1: 0; RP-2: 12.5; …", shortened after about ten items) (`CaeGlobals/DynamicTypeDescriptor/DynamicTypeDescriptor.cs`).
The grid shows the template's (first item's) value; the marker says it is not everyone's. Mind the zero-width-space
ordering prefixes that `OrderedDisplayName` adds: append to the display name, never replace it.

Once the user changes a varying property, it no longer varies: remove the marker for it (restore the original display
name), so the grid shows what will be applied.

### 0.5a Read-only properties

Properties that are per item, or that would need a selection per item, stay visible but read-only in multi mode, set
with `CustomPropertyDescriptor.SetIsReadOnly(true)` in the form's `ConfigureForMultiEdit` and kept out of the touched
set (the copier also skips read-only names, as a second guard). They still get the "(varies)" marker when they differ,
so the user can see that, for example, the loads sit on different surfaces.

Common to all forms:

- **Name** — read-only. Names always differ, so no marker; the template keeps its own name (the form title lists how
  many items are edited, e.g. "Edit 3 reference points: RP-1, RP-2, …") and the description lists all names. Never
  write a joined name into the template: `OnApply` validation and `CheckName` would see it. Skip `CheckName` in multi
  mode.
- **Region type and region name** (node set / element set / surface / reference point / selection) — read-only.
- **Item type** — the type list `lvTypes` is already disabled during an edit; sub-type selectors that rebuild the
  view (pressure type, BC type variants) are read-only.
- **Computed values** — reference point X/Y/Z when `CreatedFrom` is not `Coordinates` are already read-only in the
  single form; keep them so.

Each form adds its own (listed in the phases). Rule of thumb for the implementer: a property is read-only in multi
mode when its value only makes sense for one item (identity, geometry, a picked selection) or when changing it rebuilds
the View.

### 0.6 Composite command (`PrePoMax/Commands/000_General/CEditMultiple.cs`)

- `PreprocessCommand`, `[PmxType(next free id)]` — 10552 was the next free id on 2026-12-01, check
  `Schema_Snapshot.txt` again. Fields: `[PmxKey(0)] Command[] _commands`. The serializer already stores polymorphic
  arrays (`List<Command>` in `CommandsCollection`, `NamedClass[]` in `CActivateDeactivateMultiple`).
- Constructor `(string name, Command[] commands)`; `base(name)` gives the undo label, e.g. "Edit 3 loads".
- `Execute(Controller receiver)`: `receiver.BeginUpdateBatch()`, run each inner command's `Execute(receiver)`,
  `EndUpdateBatch()` in `finally`; wrap in `_form.BeginTreeUpdateBatch/EndTreeUpdateBatch` through a Controller method
  if the controller exposes it. `ReplaceLoad`/`ReplaceBoundaryCondition` already batch, and the batches nest, so the
  validity check and symbol redraw run once. `ReplaceMaterial` and `ReplaceSurface` do not batch; they are out of scope.
- `ToPython`: call each inner command's `ToPython(writer)`; each emitter counts itself.
- `GetCommandString`: the name plus the inner commands' strings joined.
- The inner commands are ordinary `CReplace*` instances that are never added to the history themselves.
- Not file-dependent: `CommandsCollection` asks for missing files only for top-level `IFileDependentCommand`
  (`CReplaceLoad`, `CReplaceDefinedField`, `CReplaceDistribution`, `CReplaceModelProperties`). Refuse multi-edit when
  any selected item depends on a file (imported loads and the like), with a message, rather than teaching the
  composite about nested files. The legacy dropped-load cleanup (`ILoadNamesCommand`) only concerns old histories,
  which cannot contain this command.
- Run `PmxTool schema --update Schema_Snapshot.txt` (the `AfterBuild` check fails until then). Never reuse a number.

### 0.7 Controller

In `#region Edit` or `#region General`, in the COMMANDS part: `public void EditMultipleCommand(string name,
Command[] replaceCommands)` that builds `CEditMultiple` and calls `_commands.AddAndExecute`. The per-type entry points
build the inner commands, because some single replace `...Command` methods do work before recording:
`ReplaceModelReferencePointCommand` copies `RefNodeId`/`RotNodeId` from the old point and calls
`CheckReferencePointNodeIds`. Factor that pre-work into a private method that both the single and the multi path call,
so the inner `CReplaceModelReferencePoint` gets the same state the single path would record.

`APIs/Python/Test_Scripts/Audit_API_Coverage.py` requires every public `XxxCommand` in `Controller.cs` to be called
from a gateway in `PrePoMax/Python/Commands/` or be listed in its `EXCEPTIONS`; add the new ones to `EXCEPTIONS` with
the reason "UI multi-edit; the Python API edits items one at a time". It also requires `ToPython` on every command
class, which `CEditMultiple` has.

### 0.8 Form opt-in

A form supports multi-edit by implementing a PrePoMax interface, e.g. `IFormMultiEdit`:

```csharp
object CreateViewForItem(string stepName, string itemName);        // deep clone of the model item, wrapped
Command CreateReplaceCommand(string stepName, string oldItemName, object view);
void ConfigureForMultiEdit();                                       // hide or lock per-item properties
```

and in `OnApply`, in multi mode, after its usual validation of the template: for each selected item call
`CreateViewForItem`, `CopyTouchedProperties`, then `CreateReplaceCommand`, and finally
`_controller.EditMultipleCommand(...)`. If nothing was touched, apply nothing (as the single path does with
`_propertyItemChanged`). Put that loop in one shared helper so each form only adds a few lines.

Per-item state the forms must not apply in multi mode: `Internal` hiding of the original while editing, `Highlight()`
of the template only (highlight nothing in phase 1; highlighting all items is a later improvement —
`UpdateHighlightOnUiThread` throws if two `IFormHighlight` forms are visible, so do it inside one form),
`ItemSetDataEditor` selection, `CheckName`.

## Phase 1 — reference points (model and results view)

`PrePoMax/Forms/31_ReferencePoint/FrmReferencePoint.cs`, `ViewFeReferencePoint.cs`, `CReplaceModelReferencePoint`,
`CReplaceResultReferencePoint`.

- `ConfigureForMultiEdit`: Name read-only (0.5a). `CreatedFrom` offers only `Coordinates` plus the template's current
  value: the selection-based values need a pick per point, and `BoundingBoxCenter`/`CenterOfGravity` need a region,
  which is read-only. Region type and node set/surface read-only. Name visibility, colour and the rest are ordinary
  properties. X/Y/Z are editable only when every point is (or is being switched to) `Coordinates`; otherwise
  read-only.
- Switching to `Coordinates` copies only `CreatedFrom`: each point keeps the X/Y/Z its last update left
  (`FeMesh.UpdateReferencePoint` now keeps the old coordinates when the creation nodes are gone). Clear
  `CreationData`/`CreationIds` for points whose `CreatedFrom` became `Coordinates` so the stale selection does not
  linger; check whether the single path does the same and match it.
- `OnPropertyGridPropertyValueChanged` calls `SetSelectItem()` and `UpdateReferencePoint` on the template; in multi
  mode skip `SetSelectItem` (no picking). The real coordinates of each point are recomputed by
  `Controller.ReplaceModelReferencePoint` → `ReselectModelReferencePoint` on execute.
- Results-view reference points (decided: in phase 1) go through `EditResultReferencePoint` and
  `CReplaceResultReferencePoint`, a `PostprocessCommand`. The composite's base class decides which Regenerate phase
  replays it, so there are two composite classes sharing one implementation: `CEditMultiple` (`PreprocessCommand`) and
  `CEditMultipleResults` (`PostprocessCommand`), each with its own `[PmxType]` id. Do the model side first and test it,
  then the results side. Rename section 0.6 accordingly.

## Phase 2 — loads, boundary conditions, defined fields

`FrmLoad` (+ `View*` per load type), `FrmBoundaryCondition`, `FrmDefinedField`; `CReplaceLoad`, `CReplaceBC`,
`CReplaceDefinedField`.

- Same concrete type only (all `CLoad`, all `DLoad`...). The type list `lvTypes` is already disabled during an edit;
  keep it so. Pressure sub-types: `ChangePressureType` rebuilds the view, so allow multi-edit only when all items have
  the same sub-type, or lock the sub-type property.
- Items may come from different steps; the step names travel with each item and each inner `CReplace*` gets its own.
- Region (decided: not editable): `RegionType` and the region name properties are read-only (0.5a). Amplitude,
  coordinate system, magnitudes, components, phase, active state are the intended targets.
- The "more than 5 nodes" `MessageBox` confirmations in `FrmLoad.OnApply` are per region; skip them in multi mode
  since regions do not change.
- Name uniqueness is per step and names do not change, so `CheckName` is skipped.

## Phase 3 — candidates, each its own small step

Constraints (`CReplaceConstraint`; region pairs stay per item), contact pairs, surface interactions, sections,
history and field outputs, mesh setup items, part properties (colour already has its own command; element type or
thickness edits). Skip materials (nested property lists), amplitudes and distributions (tables), steps (step controls
are separate commands), surfaces (`ReplaceSurface` rebuilds faces and does not batch).

## Out of scope

Mixed types in one edit, multi-rename, editing selection-based regions, main-menu multi-edit, a Python API for
multi-edit.

## Verification

There is no C# test project and the feature is UI only, so:

1. Build the touched projects (`/build` skill; `PrePoMax` only through `PrePoMax.sln`). The `AfterBuild` schema
   check must pass after `PmxTool schema --update`.
2. `Run_Tests.py --filter Audit_ Test_Api Test_Model_Constraints Test_Model_BCs Test_Model_Region_Coverage` against a
   copy of the build output (`--exe <copy>\PrePoMax.com`), once at the end.
3. Leave a manual checklist for the user in the morning, covering at least:
   - Three circle-centre reference points, delete their geometry, multi-edit → Coordinates: each keeps its own
     location, all valid, one undo step reverts all three, Regenerate History reproduces the result.
   - Multi-edit two CLoads in different steps changing only F2: F1/F3 and regions stay per item.
   - A property that differs shows "(varies)"; an untouched varying property keeps each item's value.
   - Export the history as a Python journal (`PythonJournalExporter`) and confirm one replace block per item, no
     `# NOT EMITTED`.
   - Save, reopen the `.pmx` and the `.pmh`; undo/redo labels read "Edit N …".
4. Do not commit unless the user asked for it; commits carry no Claude attribution (see `CLAUDE.md`).

## Decisions (user, 2026-12-01)

1. Differing values are marked "(varies)" in the property name (0.5).
2. Regions are not editable in multi-edit; they are shown read-only (0.5a).
3. Results-view reference points are part of phase 1.
4. Main-menu Edit stays single-item; multi-edit is a model tree feature only.
5. Per-item properties (name, regions, item type, computed values) are shown read-only, not hidden (0.5a).
