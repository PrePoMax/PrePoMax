// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using CadKernel;
using CaeMesh;

namespace PrePoMax
{
    // One output of a CadOperationResult: its parts are imported from their data, and the counts and the origins are
    // read from the result instead of from the visualization files and the side files the processes wrote
    internal class OutputCadResultGeometry : CadResultGeometry
    {
        // Variables                                                                                                                
        private readonly CadOperationResult _result;
        private readonly CadOperationOutput _output;


        // Properties                                                                                                               
        public CadOperationOutput Output { get { return _output; } }
        public override string Extension { get { return ".brep"; } }


        // Constructor                                                                                                              
        public OutputCadResultGeometry(CadOperationResult result, CadOperationOutput output)
        {
            _result = result;
            _output = output;
        }


        // Methods                                                                                                                  
        public override string[] ImportAsPart(Controller controller, bool showError)
        {
            CadPartData part = _output.Parts.Length == 1 && _output.Parts[0].Kind != CadPartKindEnum.Compound ?
                               _output.Parts[0] : null;
            return controller.ImportCADPartFromData(part, showError);
        }
        public override void ImportAsCompound(Controller controller, string[] createdFromPartNames, Guid? targetGroupId,
                                              out string compoundPartName, out string[] importedPartNames,
                                              string keptCompoundPartName, int keptCompoundPartId)
        {
            using (ICadPartList parts = new CadPartArray(_output.Parts))
            {
                controller.ImportCompoundFromParts(parts, "the result of the operation", createdFromPartNames,
                                                   targetGroupId, out compoundPartName, out importedPartNames,
                                                   keptCompoundPartName, keptCompoundPartId);
            }
        }
        public override int GetNumberOfSolids(Controller controller)
        {
            return _output.NumOfSolids < 0 ? 1 : _output.NumOfSolids;
        }
        public override bool TryGetBodyCounts(Controller controller, out int numOfSolids, out int numOfShells)
        {
            numOfSolids = Math.Max(_output.NumOfSolids, 0);
            numOfShells = Math.Max(_output.NumOfShells, 0);
            return _output.BodiesCounted;
        }
        // InputBodyCounts holds the solids and the shells of each input, in the order of the inputs
        public override bool TryGetInputBodyCounts(Controller controller, GeometryPart part, out int numOfSolids,
                                                   out int numOfShells)
        {
            int[] counts = _result.GetArray(CadOperationArrayEnum.InputBodyCounts);
            numOfSolids = 0;
            numOfShells = 0;
            if (counts == null || counts.Length < 2 || counts[0] < 0 || counts[1] < 0) return false;
            numOfSolids = counts[0];
            numOfShells = counts[1];
            return true;
        }
        public override int[] ReadSplitOrigins(Controller controller, int numOfSolids, int numOfSourceSolids)
        {
            return controller.CheckSplitGeometryOrigins(_result.GetArray(CadOperationArrayEnum.SplitOrigins), numOfSolids,
                                                        numOfSourceSolids);
        }
        public override string GetImportError(bool asCompound, int numOfSubParts)
        {
            CadPartData[] parts = _output.Parts;
            if (!asCompound)
            {
                if (parts.Length != 1 || parts[0].Kind == CadPartKindEnum.Compound) return "it is not one part";
                if (parts[0].Failed || parts[0].VisData == null)
                    return parts[0].Error ?? "it could not be visualized";
                return null;
            }
            if (parts.Length == 0 || parts[0].Kind != CadPartKindEnum.Compound) return "it is not a compound";
            if (parts[0].Failed || parts.Length == 1) return parts[0].Error ?? "it has no sub parts";
            if (numOfSubParts >= 0 && parts.Length - 1 != numOfSubParts)
                return "it has " + (parts.Length - 1) + " sub parts instead of " + numOfSubParts;
            for (int i = 1; i < parts.Length; i++)
            {
                if (parts[i].Failed || parts[i].VisData == null)
                    return "its sub part " + parts[i].LegacyName + " could not be visualized" +
                           (parts[i].Error != null ? ": " + parts[i].Error : "");
            }
            return null;
        }
        public override string GetSplitReplaceImportError()
        {
            return GetImportError(GetNumberOfSolids(null) > 1, -1);
        }
        public override int[][] ReadCompoundOrigins(Controller controller, int numOfSolids, int numOfSourceSolids)
        {
            return Controller.CheckCompoundGeometryOrigins(_result.GetArray(CadOperationArrayEnum.CompoundOriginOffsets),
                                                           _result.GetArray(CadOperationArrayEnum.CompoundOrigins),
                                                           numOfSolids, numOfSourceSolids);
        }
    }
}
