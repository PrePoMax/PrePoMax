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
    // The geometry a CAD operation gave, as the shared follow-up routines of the Controller (F1 to F7: replace a part,
    // import a compound, the split replaces, the compound replaces) use it: either the file the processes wrote, read
    // by today's code, or an output of a CadOperationResult. The file form keeps the calls of the routines exactly as
    // they were; the data form answers the same questions from the result
    internal abstract class CadResultGeometry
    {
        // Properties                                                                                                               
        // The extension the model is told the geometry was imported from
        public abstract string Extension { get; }


        // Static methods                                                                                                           
        public static CadResultGeometry FromFile(string fileName)
        {
            return new FileCadResultGeometry(fileName);
        }
        public static CadResultGeometry FromOutput(CadOperationResult result, CadOperationOutput output)
        {
            return new OutputCadResultGeometry(result, output);
        }


        // Methods                                                                                                                  
        // F1: adds the geometry as one part
        public abstract string[] ImportAsPart(Controller controller, bool showError);
        // F3: adds the geometry as a compound part with its solids or shells
        public abstract void ImportAsCompound(Controller controller, string[] createdFromPartNames, Guid? targetGroupId,
                                              out string compoundPartName, out string[] importedPartNames,
                                              string keptCompoundPartName, int keptCompoundPartId);
        // The solids the visualization of the geometry counts; a visualization that failed counts one
        public abstract int GetNumberOfSolids(Controller controller);
        // The solids and the shells the visualization of the geometry counts, false when it failed
        public abstract bool TryGetBodyCounts(Controller controller, out int numOfSolids, out int numOfShells);
        // The same for the part the operation was made on, as it was
        public abstract bool TryGetInputBodyCounts(Controller controller, GeometryPart part, out int numOfSolids,
                                                   out int numOfShells);
        // Per solid of the result of a split the solid it was cut from, null after the message when there is no answer
        public abstract int[] ReadSplitOrigins(Controller controller, int numOfSolids, int numOfSourceSolids);
        // Per solid of a compound the solids of the parts it lies in
        public abstract int[][] ReadCompoundOrigins(Controller controller, int numOfSolids, int numOfSourceSolids);
        // Null when the geometry can be taken in as one part, or as a compound whose every sub part can be taken in,
        // numOfSubParts of them unless it is negative, else why not; checked before the model is changed. A file the
        // processes wrote is read only when it is taken in, as before
        public string GetImportError(bool asCompound)
        {
            return GetImportError(asCompound, -1);
        }
        public virtual string GetImportError(bool asCompound, int numOfSubParts)
        {
            return null;
        }
        // The same for the form ReplaceSplitGeometryPart takes it in: a compound for more than one solid, else a part
        public virtual string GetSplitReplaceImportError()
        {
            return null;
        }
    }
}
