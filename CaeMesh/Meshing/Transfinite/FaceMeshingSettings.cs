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
        private void Add(int faceId, FaceMeshing item, Dictionary<int, BasePart> partIdPart)
        {
            FaceMeshing other;
            if (_faceIdItem.TryGetValue(faceId, out other) &&
                (other.Type != item.Type || (item.Type == FaceMeshingTypeEnum.Transfinite &&
                                             other.TrianglePattern != item.TrianglePattern)))
                throw new CaeException("The mesh setup items " + other.Name + " and " + item.Name + " ask for different " +
                                       "meshes on " + GetFaceName(faceId, partIdPart) + ". Keep the surface in one of them.");
            _faceIdItem[faceId] = item;
        }
        private static string GetFaceName(int faceId, Dictionary<int, BasePart> partIdPart)
        {
            return "surface " + (FeMesh.GetItemIdFromGmshTopologyId(faceId) + 1) + " of " +
                   partIdPart[FeMesh.GetPartIdFromGmshTopologyId(faceId)].Name;
        }
        /// <summary>
        /// Leaves the faces whose mesh is not decided by the detection of structured faces - the sides and the targets of
        /// a sweep - to the mesher, which accepts or refuses what is asked of them.
        /// </summary>
        public void LeaveToMesher(IEnumerable<int> faceIds, FeMesh geometry, BasePart[] parts)
        {
            if (IsEmpty) return;
            //
            Dictionary<int, int> sharedFaceIds = geometry.GetSharedSurfaceIds(parts);
            foreach (var faceId in faceIds)
            {
                int sharedFaceId;
                _undetectedFaceIds.Add(faceId);
                if (sharedFaceIds.TryGetValue(faceId, out sharedFaceId)) _undetectedFaceIds.Add(sharedFaceId);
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
        /// Refuses a triangle pattern other than the default on the faces of a mesher that lays one pattern only.
        /// </summary>
        public void RefusePatterns(BasePart[] parts, string mesherName)
        {
            foreach (var entry in _faceIdItem)
            {
                if (entry.Value.Type != FaceMeshingTypeEnum.Transfinite ||
                    entry.Value.TrianglePattern == TrianglePatternEnum.AlternateLeft) continue;
                //
                throw new CaeException(GetRefusal(GetFaceName(entry.Key, parts.ToDictionary(part => part.PartId,
                                                                                           part => part)),
                                                  FaceMeshingTypeEnum.Transfinite, mesherName + " lays only its own " +
                                                  "triangle pattern. Set the pattern to Alternate left or mesh the part " +
                                                  "by gmsh"));
            }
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
