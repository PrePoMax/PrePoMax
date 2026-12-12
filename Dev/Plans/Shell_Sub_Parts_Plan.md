# Face-group sub-parts for shell compounds

## Status (2026-12-02)

Built:

- `ShellSubPart` (`[PmxType(2154)]`), held on `GeometryPart._shellSubParts` (key 7).
- Sub-parts are made from the compounding history in `SetShellSubPartsFromSourceParts`.
- `CMoveShellFacesToSubPart` (`[PmxType(10552)]`) with the dialog `FrmMoveShellFaces`, opened from
  *Geometry → Move Faces to Sub-Part*.
- The meshing split in `FeMesh.SplitShellPartIntoSubParts`, called from `SplitShellSubPartMeshes`.
- Reserved names and ids.
- Midside node projection through the kernel ids.
- Face colours in the geometry view, and the sub-parts in the Parts legend.
- The Python calls `move_faces_to_sub_part` and `get_shell_sub_part_names`.
- `Test_Model_Shell_Sub_Parts.py`, with the model `crossing_plates.brep`.

- The sub-parts as nodes under their part in the geometry tree. Selecting or hovering over one highlights its
  faces, and renaming one runs `CRenameShellSubPart` (`[PmxType(10553)]`), which also renames its mesh part.
  The Python call is `rename_shell_sub_part`.

Revised 2026-12-02 (tree look-alike, chosen over a real shell compound, which would need every shell mesher to
handle compounds):

- `ShellSubPart` is a `NamedClass` and tags its tree node.
- A part with sub-parts shows the compound icon, and every face belongs to a sub-part. The first move adds a
  `Sub_part-N` for the faces left.
- Hide, Show, Show Only, Set Color, Reset Color and Rename on a sub-part node go through the geometry part commands.
  `Controller.SetShellSubPartsVisibility` and `SetShellSubPartsColor` route the sub-part names, and hidden sub-parts'
  faces are left out of the drawn actor.
- The dialog suggests `Sub_part-N` and lists the part's sub-parts in an editable drop-down.

Revised 2026-12-02 (one actor for each sub-part):

- In the geometry view a shell part with sub-parts is drawn as one actor for each sub-part, named after it, with the
  edges of its faces and its own pick data (`GetShellSubPartActorData`, `GetShellSubPartVolumeGridData`). Faces of no
  sub-part are drawn as an actor named after the part.
- The controller keeps working with part names. `GetActorNamesOfParts` and `GetPartNamesOfActors` translate where
  `FrmMain` hands names to the view or takes picked names from it.
- Hide and Show act on the actor of the sub-part, so its edges go with it. A sub-part has a transparency of its own,
  held in the alpha of its colour; colour and transparency set on the part are handed on to its sub-parts.
- A click on a sub-part in the view selects its part, and a click on a sub-part of the selected part selects the
  sub-part, as for the sub-parts of a compound.
- A box or a point selection does not reach the faces of a hidden sub-part.

- An operation that rebuilds the geometry of the part (Delete Faces, Offset Face, Split Face, ...) hands the sub-parts
  on to the rebuilt part: `CopyShellSubPartsToRebuiltPart` gives each rebuilt face the sub-part of the old faces it
  lies on. Deleting all faces of a sub-part with Delete Faces deletes the sub-part.

Not built:

- The pieces Delete Faces splits off into parts of their own get no sub-parts.

A sub-part left without faces is kept until the next mesh replaces its mesh part, and is then dropped.

## Goal

A shell compound (the `Compound-N` shell part that compounding CAD shells produces) can be divided into sub-parts, each
a group of its geometry faces. The compound is still meshed as one shell, so the mesh stays conforming. After meshing,
every sub-part is its own mesh part, and the sub-parts share their boundary nodes. A section, a colour, hiding and
transparency then work per sub-part, through the existing part commands.

## What exists

- Compounding CAD shells (`ImportDividedBrepCompoundPart`, `Controller.cs` ~3031) only renames each imported shell to
  `Compound-N`. Nothing records which part a face came from.
- A meshed shell part numbers its visualization faces as its geometry part does: mesh face i is geometry face i, as long
  as the face counts are equal. `CanProjectMidNodesToGeometry` relies on this.
  - `FaceKernelIds` holds the OCC id of each face, and it survives a re-import of the same CAD.
- `FeMesh.CreatePartsFromElementSets` splits a mesh part by elements and keeps the shared nodes.
  - It renumbers the part ids without the reserved ids, so the ids have to be set again afterwards.
  - It rebuilds the visualization faces by feature angle, so the face-to-geometry order is lost.
- Split solid compounds already have sub-parts with reserved names and ids (`CellSubPartNames`, `CellSubPartIds`).
  `GetReservedPartNames`/`GetReservedPartIds` and the remesh bookkeeping (`RelatedPartNames`) know about them. Shell
  sub-parts follow the same pattern.

## Design

### Data (`CaeMesh/Parts/GeometryPart.cs`)

New optional stored fields on `GeometryPart`, with new `[PmxKey]` numbers and `[OptionalField]`:

- `_shellSubPartNames : string[]` – the sub-parts in tree order.
- `_shellSubPartIds : int[]` – a reserved part id for each, the same way split sub-parts hold one.
- `_shellSubPartFaceKernelIds : int[][]` – the OCC face ids of each sub-part. Kernel ids rather than face indices,
  since they stay valid when the CAD is re-imported.
- `_createdFromPartNames : string[]` – set when shells are compounded, so the compounding history is known later.

Faces that belong to no sub-part stay in the part itself, which keeps its own name. Old files have none of these fields
and behave exactly as today.

`FeModel.GetReservedPartNames`/`GetReservedPartIds` also return the shell sub-part names and ids.

### Commands (`PrePoMax/Commands/0030_Geometry/01_Part/`)

Both commands get new `[PmxType]` ids, followed by `PmxTool schema --update`.

1. **Sub-parts are created automatically when shells are compounded.** This needs no new command: the existing
   compound command does it.
   - Each face of the compound goes to the source part nearest to it. The source parts are still in the geometry,
     hidden.
   - The nearest part is found by the distance from the centroids of the face's cells to the source part's triangles.
   - Each sub-part is named after its source part, with the next free name and id.
   - Regenerating old histories the same way as before is not required, so it is fine that an old model gets
     sub-parts when it is regenerated.
2. **`CMoveShellFacesToSubPart(partName, faceGeometryIds, subPartName)`**, menu item *Move faces to sub-part*.
   - Faces are picked with the geometry surface selection and stored as kernel ids.
   - The target is an existing sub-part, a new name, or empty to return the faces to the part.
   - A sub-part left with no faces is removed.
3. **Rename and delete sub-part.** Small commands, the same as `CRenameSplitSubPart`.

Each command follows the usual pairs: `Controller.XxxCommand` records it and `Controller.Xxx` executes it. Each also
gets a Python gateway call and a line in `Python_API_Overview.md`.

### View

- The model tree lists the sub-parts under the shell compound, as the cells of a split compound are listed.
- Selecting a sub-part in the tree highlights its faces.
- In the geometry view, *Annotate with colours → Parts* colours each face by its sub-part, through the per-face colour
  table that `SetMeshTypeFaceColors` already uses. This is the "which face is where" view before meshing.

### Meshing (`FeModel.PrepareGeneratedMeshFromMeshFile`)

After the mesh part is renamed to the geometry part name, a shell part with sub-parts is split:

1. Check that the mesh part and the geometry part have the same face count. If not, write a warning and leave the mesh
   unsplit.
2. Map each kernel id to its face index through the geometry part's `FaceKernelIds`, then collect each sub-part's
   element ids from `Visualization.GetSurfaceIdElementIds()`.
   - Before splitting, keep the node set and kernel id of every face.
3. Call `CreatePartsFromElementSets` with one internal element set per sub-part, and rename the new parts to the
   sub-part names.
4. Renumber each resulting part's visualization surfaces against the kept face node sets
   (`RenumberVisualizationSurfaces(part, surfaceIdNodeIds)`, as `FitPartToGeometryPart` does). The faces then follow the
   geometry again, and each part gets its own `FaceKernelIds`.
   - Edges get the same treatment, using `RenumberPartVisualizationEdges`.
5. `PrepareGeneratedMesh` adds the sub-part names to `RelatedPartNames`, so a remesh replaces them.
6. `GetPartIdOfMeshPart` returns the reserved sub-part id.
7. `GetGeometryPartOfMeshPart` returns the shell part for a sub-part name, so element types and colours are carried.
   Each sub-part gets its own colour from the colour table.

Projecting midside nodes onto the geometry also works for the sub-parts.
- After step 4, every face of a sub-part mesh part carries the kernel id of its geometry face, and the geometry part
  holds the same kernel ids.
- `CanProjectMidNodesToGeometry` resolves a sub-part name to the shell part and compares the sub-part's faces with the
  shell part's faces by kernel id, not by count.
- The projection is given the shell part's CAD, with the face and edge indices of the sub-part translated to the shell
  part's indices.

### Tests

New `APIs/Python/Test_Scripts/Test_Model_Shell_Sub_Parts.py`:

1. Two intersecting shell plates are compounded and divided into sub-parts from the compounding history.
2. A few faces are moved to a new sub-part.
3. The part is meshed. The script checks that there are three mesh parts and that the element counts add up to the
   unsplit mesh.
4. It checks that the sub-parts share their boundary nodes, and that sections assigned per sub-part leave no element
   missing.
5. The part is remeshed, and the script checks that the parts and sections survive.
6. Regenerating the history gives the same result.

Then the `Test_Model_Meshing*`, `Test_Model_Constraints` and `Test_Api` groups.

## Open points

- Whether faces left unassigned should stay in the part itself (proposed) or the part should always be fully divided.
- Whether a solid compound should get the same per-face sub-parts. Proposed: no, its sub-parts are solids already.
