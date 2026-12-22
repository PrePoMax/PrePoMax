// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Linq;
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// What the face meshing items ask of the faces of the parts meshed together, by the gmsh topology ids of the faces.
    /// A face two parts share is one face of the mesh, so it is asked for on both, whichever it was selected on.
    /// </summary>
    public class FaceMeshingSettings
    {
        // Variables
        private readonly Dictionary<int, FaceMeshing> _faceIdItem = new Dictionary<int, FaceMeshing>();
        private readonly HashSet<int> _undetectedFaceIds = new HashSet<int>();
        private readonly Dictionary<int, VolumeElementsEnum> _faceIdElements = new Dictionary<int, VolumeElementsEnum>();


        // Properties
        public bool IsEmpty { get { return _faceIdItem.Count == 0; } }
        public bool HasTransfiniteFaces
        {
            get { return _faceIdItem.Values.Any(item => item.Type == FaceMeshingTypeEnum.Transfinite); }
        }
        public HashSet<int> FreeFaceIds
        {
            get
            {
                return new HashSet<int>(_faceIdItem.Where(entry => entry.Value.Type == FaceMeshingTypeEnum.Free)
                                                   .Select(entry => entry.Key));
            }
        }
        // Only the selected faces: the mesh is carried along a sweep, the elements are asked for where they were selected
        public HashSet<int> PyramidFaceIds { get { return GetFaceIds(VolumeElementsEnum.Pyramids); } }
        public HashSet<int> TriangleFaceIds { get { return GetFaceIds(VolumeElementsEnum.Tetrahedra); } }
        public Dictionary<int, int> TransfiniteFaceIdPattern
        {
            get
            {
                return _faceIdItem.Where(entry => entry.Value.Type == FaceMeshingTypeEnum.Transfinite)
                                  .ToDictionary(entry => entry.Key, entry => (int)entry.Value.TrianglePattern);
            }
        }


        // Constructors
        public FaceMeshingSettings(FeMesh geometry, BasePart[] parts, IEnumerable<MeshSetupItem> meshSetupItems)
        {
            if (meshSetupItems == null) return;
            //
            Dictionary<int, BasePart> partIdPart = parts.ToDictionary(part => part.PartId, part => part);
            Dictionary<int, int> sharedFaceIds = null;
            foreach (var item in meshSetupItems.OfType<FaceMeshing>())
            {
                if (!item.Active || !item.Valid || item.CreationIds == null) continue;
                //
                foreach (var geometryId in item.CreationIds)
                {
                    int[] itemTypePartIds = FeMesh.GetItemTypePartIdsFromGeometryId(geometryId);
                    if (!((GeometryType)itemTypePartIds[1]).IsSurface()) continue;
                    if (!partIdPart.ContainsKey(itemTypePartIds[2])) continue;
                    //
                    int faceId = FeMesh.GmshTopologyId(itemTypePartIds[0], itemTypePartIds[2]);
                    Add(faceId, item, partIdPart);
                    //
                    if (parts.Length == 1) continue;
                    if (sharedFaceIds == null) sharedFaceIds = geometry.GetSharedSurfaceIds(parts);
                    int sharedFaceId;
                    if (sharedFaceIds.TryGetValue(faceId, out sharedFaceId)) Add(sharedFaceId, item, partIdPart);
                }
            }
        }


        // Methods
        private HashSet<int> GetFaceIds(VolumeElementsEnum elements)
        {
            return new HashSet<int>(_faceIdElements.Where(entry => entry.Value == elements).Select(entry => entry.Key));
        }
        private void Add(int faceId, FaceMeshing item, Dictionary<int, BasePart> partIdPart)
        {
            FaceMeshing other;
            if (_faceIdItem.TryGetValue(faceId, out other) &&
                (!AskTheSame(other, item) || other.VolumeElements != item.VolumeElements))
                throw new CaeException("The mesh setup items " + other.Name + " and " + item.Name + " ask for different " +
                                       "meshes on " + GetFaceName(faceId, partIdPart) + ". Keep the surface in one of them.");
            _faceIdItem[faceId] = item;
            if (item.VolumeElements != VolumeElementsEnum.PartSettings) _faceIdElements[faceId] = item.VolumeElements;
        }
        private static string GetFaceName(int faceId, Dictionary<int, BasePart> partIdPart)
        {
            return "surface " + (FeMesh.GetItemIdFromGmshTopologyId(faceId) + 1) + " of " +
                   partIdPart[FeMesh.GetPartIdFromGmshTopologyId(faceId)].Name;
        }
        /// <summary>
        /// Carries the settings along the lines of faces the blocks of a sweep copy one mesh over. What is asked of a target
        /// is asked of its sources, down to the ones that are meshed, and a target of free sources is free as well. A block
        /// of several sources does not tell which of them a target copies, so there the target asks it of every source that
        /// has no setting of its own.
        /// </summary>
        public void CarryAlongSweep(int[][] sourceFaceIds, int[][] sideFaceIds, int[][] targetFaceIds, FeMesh geometry,
                                    BasePart[] parts)
        {
            if (IsEmpty || sourceFaceIds == null || targetFaceIds == null) return;
            //
            Dictionary<int, BasePart> partIdPart = parts.ToDictionary(part => part.PartId, part => part);
            Dictionary<int, int> sharedFaceIds = geometry.GetSharedSurfaceIds(parts);
            Func<int, int> getFirstId = id => sharedFaceIds.TryGetValue(id, out int sharedId) ? Math.Min(id, sharedId) : id;
            int[][] sources = sourceFaceIds.Select(ids => ids.Select(getFirstId).Distinct().ToArray()).ToArray();
            int[][] targets = targetFaceIds.Select(ids => ids.Select(getFirstId).Distinct().ToArray()).ToArray();
            HashSet<int> sides = new HashSet<int>((sideFaceIds ?? new int[0][]).SelectMany(ids => ids).Select(getFirstId));
            HashSet<int> selectedIds = new HashSet<int>(_faceIdItem.Keys.Select(getFirstId));
            Action<int, FaceMeshing> set = (faceId, item) =>
            {
                _faceIdItem[faceId] = item;
                if (sharedFaceIds.TryGetValue(faceId, out int sharedId)) _faceIdItem[sharedId] = item;
            };
            // From the targets to their sources
            Dictionary<int, int> faceIdSelectedId = selectedIds.ToDictionary(id => id, id => id);
            Queue<int> faceIds = new Queue<int>(selectedIds.OrderBy(id => id));
            while (faceIds.Count > 0)
            {
                int faceId = faceIds.Dequeue();
                FaceMeshing item = _faceIdItem[faceId];
                for (int i = 0; i < targets.Length; i++)
                {
                    if (!targets[i].Contains(faceId) || sources[i].Contains(faceId)) continue;
                    //
                    bool carried = false;
                    int otherId = -1;
                    foreach (var sourceId in sources[i])
                    {
                        FaceMeshing other;
                        if (_faceIdItem.TryGetValue(sourceId, out other))
                        {
                            if (AskTheSame(other, item)) carried = true;
                            else if (sources[i].Length > 1 && selectedIds.Contains(sourceId)) otherId = sourceId;
                            else ThrowSweepConflict(faceIdSelectedId[faceId], faceIdSelectedId[sourceId], partIdPart);
                            continue;
                        }
                        if (item.Type == FaceMeshingTypeEnum.Free && sides.Contains(sourceId))
                            throw new CaeException(GetRefusal(GetFaceName(faceIdSelectedId[faceId], partIdPart), item.Type,
                                                              "the sweep copies its mesh from " +
                                                              GetFaceName(sourceId, partIdPart) + ", which is a side of " +
                                                              "another swept cell and needs the grid of its layers"));
                        set(sourceId, item);
                        faceIdSelectedId[sourceId] = faceIdSelectedId[faceId];
                        faceIds.Enqueue(sourceId);
                        carried = true;
                    }
                    if (!carried) ThrowSweepConflict(faceIdSelectedId[faceId], otherId, partIdPart);
                }
            }
            // From the free sources to their targets
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < targets.Length; i++)
                {
                    FaceMeshing item;
                    if (!sources[i].All(id => _faceIdItem.TryGetValue(id, out item) &&
                                              item.Type == FaceMeshingTypeEnum.Free)) continue;
                    foreach (var targetId in targets[i].Where(id => !_faceIdItem.ContainsKey(id) && !sides.Contains(id)))
                    {
                        set(targetId, _faceIdItem[sources[i][0]]);
                        changed = true;
                    }
                }
            }
        }
        private void ThrowSweepConflict(int faceId, int otherFaceId, Dictionary<int, BasePart> partIdPart)
        {
            throw new CaeException("The mesh setup items " + _faceIdItem[faceId].Name + " and " +
                                   _faceIdItem[otherFaceId].Name + " ask for different meshes on " +
                                   GetFaceName(faceId, partIdPart) + " and " + GetFaceName(otherFaceId, partIdPart) +
                                   ", which the sweep gives the same mesh. Keep one of the surfaces or set both alike.");
        }
        private static bool AskTheSame(FaceMeshing item, FaceMeshing other)
        {
            return item.Type == other.Type && (item.Type == FaceMeshingTypeEnum.Free || HasPyramids(item) ||
                                               HasPyramids(other) || item.TrianglePattern == other.TrianglePattern);
        }
        private static bool HasPyramids(FaceMeshing item)
        {
            return item.Type == FaceMeshingTypeEnum.Transfinite && item.VolumeElements == VolumeElementsEnum.Pyramids;
        }
        /// <summary>
        /// Leaves the faces whose mesh is not decided by the detection of structured faces - the sides and the targets of
        /// a sweep - to the mesher, which accepts or refuses what is asked of them. A target that is a source as well is
        /// detected, since it may be the one a ring of cells starts from.
        /// </summary>
        public void LeaveToMesher(IEnumerable<int> faceIds, HashSet<int> sourceFaceIds, FeMesh geometry, BasePart[] parts)
        {
            if (IsEmpty) return;
            //
            Dictionary<int, int> sharedFaceIds = geometry.GetSharedSurfaceIds(parts);
            foreach (var faceId in faceIds)
            {
                int sharedFaceId;
                bool isShared = sharedFaceIds.TryGetValue(faceId, out sharedFaceId);
                if (sourceFaceIds.Contains(faceId) || (isShared && sourceFaceIds.Contains(sharedFaceId))) continue;
                //
                _undetectedFaceIds.Add(faceId);
                if (isShared) _undetectedFaceIds.Add(sharedFaceId);
            }
        }
        public bool IsLeftToMesher(int faceId, BasePart part)
        {
            return _undetectedFaceIds.Contains(FeMesh.GmshTopologyId(faceId, part.PartId));
        }
        public bool IsFree(int faceId, BasePart part)
        {
            FaceMeshing item;
            return _faceIdItem.TryGetValue(FeMesh.GmshTopologyId(faceId, part.PartId), out item) &&
                   item.Type == FaceMeshingTypeEnum.Free;
        }
        public bool IsTransfinite(int faceId, BasePart part)
        {
            FaceMeshing item;
            return _faceIdItem.TryGetValue(FeMesh.GmshTopologyId(faceId, part.PartId), out item) &&
                   item.Type == FaceMeshingTypeEnum.Transfinite;
        }
        /// <summary>
        /// Whether a face is meshed with quadrilaterals by a mesher that makes them, or not, where nothing is asked of it.
        /// </summary>
        public bool HasQuads(int faceId, BasePart part, bool mesherQuads)
        {
            VolumeElementsEnum elements;
            if (!_faceIdElements.TryGetValue(FeMesh.GmshTopologyId(faceId, part.PartId), out elements)) return mesherQuads;
            return elements == VolumeElementsEnum.Pyramids;
        }
        /// <summary>
        /// Refuses the triangles asked for on a face of the parts by a mesher that makes only quadrilaterals.
        /// </summary>
        public void RefuseTriangles(string mesherName, IEnumerable<BasePart> parts)
        {
            HashSet<int> faceIds = TriangleFaceIds;
            if (faceIds.Count == 0) return;
            throw new CaeException(GetTrianglesRefusal(GetFaceName(faceIds.Min(),
                                                                   parts.ToDictionary(part => part.PartId, part => part)),
                                                       mesherName + " meshes it with quadrilaterals"));
        }
        public static string GetTrianglesRefusal(string faceName, string reason)
        {
            return Char.ToUpper(faceName[0]) + faceName.Substring(1) + " cannot be meshed by triangles, as its face meshing " +
                   "item set to tetrahedra asks: " + reason + ". Mesh the part by Netgen or without the " +
                   "recombination of its mesher.";
        }
        public TrianglePatternEnum GetTrianglePattern(int faceId, BasePart part)
        {
            return IsTransfinite(faceId, part) ? _faceIdItem[FeMesh.GmshTopologyId(faceId, part.PartId)].TrianglePattern :
                                                 TrianglePatternEnum.AlternateLeft;
        }
        /// <summary>
        /// The message that refuses the meshing for a face that cannot be meshed as its face meshing item asks.
        /// </summary>
        public static string GetRefusal(string faceName, FaceMeshingTypeEnum type, string reason)
        {
            return Char.ToUpper(faceName[0]) + faceName.Substring(1) + " cannot be meshed " +
                   (type == FaceMeshingTypeEnum.Free ? "free" : "transfinite") +
                   ", as its face meshing item asks: " + reason + ".";
        }
    }
}
