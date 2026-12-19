// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.IO;
using CaeMesh;

namespace PrePoMax
{
    // The geometry in the file an operation process wrote, used by the routines exactly as before the data form existed
    internal class FileCadResultGeometry : CadResultGeometry
    {
        // Variables                                                                                                                
        private readonly string _fileName;


        // Properties                                                                                                               
        public string FileName { get { return _fileName; } }
        public override string Extension { get { return Path.GetExtension(_fileName); } }


        // Constructor                                                                                                              
        public FileCadResultGeometry(string fileName)
        {
            _fileName = fileName;
        }


        // Methods                                                                                                                  
        public override string[] ImportAsPart(Controller controller, bool showError)
        {
            string extension = Extension;
            if (extension == ".brep") return controller.ImportBrepPartFile(_fileName, showError);
            else if (extension == ".stl") return controller.ImportStlPartFile(_fileName);
            else throw new NotSupportedException();
        }
        public override void ImportAsCompound(Controller controller, string[] createdFromPartNames, Guid? targetGroupId,
                                              out string compoundPartName, out string[] importedPartNames,
                                              string keptCompoundPartName, int keptCompoundPartId)
        {
            controller.ImportBrepCompoundPart(_fileName, createdFromPartNames, targetGroupId, out compoundPartName,
                                              out importedPartNames, keptCompoundPartName, keptCompoundPartId);
        }
        public override int GetNumberOfSolids(Controller controller)
        {
            return controller.GetNumberOfSplitGeometrySolids(_fileName);
        }
        public override bool TryGetBodyCounts(Controller controller, out int numOfSolids, out int numOfShells)
        {
            return controller.TryGetSplitGeometryBodyCounts(_fileName, out numOfSolids, out numOfShells);
        }
        public override bool TryGetInputBodyCounts(Controller controller, GeometryPart part, out int numOfSolids,
                                                   out int numOfShells)
        {
            return controller.TryGetSplitGeometryPartBodyCounts(part, out numOfSolids, out numOfShells);
        }
        public override int[] ReadSplitOrigins(Controller controller, int numOfSolids, int numOfSourceSolids)
        {
            return controller.ReadSplitGeometryOrigins(_fileName, numOfSolids, numOfSourceSolids);
        }
        public override int[][] ReadCompoundOrigins(Controller controller, int numOfSolids, int numOfSourceSolids)
        {
            return controller.ReadCompoundGeometryOrigins(_fileName, numOfSolids, numOfSourceSolids);
        }
    }
}
