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
using System.Text;
using System.Threading.Tasks;
using CaeModel;
using CaeMesh;
using CaeGlobals;

namespace FileInOut.Output.Calculix
{
    [PmxType(3153)]
    internal class CalLoad : CalculixKeyword
    {
        // Variables                                                                                                                
        [PmxKey(0)] private OpTypeEnum _opType;


        // Properties                                                                                                               
        public OpTypeEnum OpType { get { return _opType; } set { _opType = value; } }
        // Output-only option; not part of the persisted keyword data.
        public bool FEMasterExport { get; set; }


        // Constructor                                                                                                              
        public CalLoad()
        {
            _opType = OpTypeEnum.None;
        }


        // Methods                                                                                                                  
        protected void ApplyShellPressureConvention(FeSurfaceFaceTypes surfaceFaceType, FeFaceName faceName,
                                                    ref string faceKey, ref double magnitude)
        {
            if (surfaceFaceType != FeSurfaceFaceTypes.ShellFaces) return;
            // CalculiX uses the element normal for shell pressures, whereas FEMaster
            // uses the selected face normal (S1 = SPOS, S2 = SNEG in FEMaster).
            if (FEMasterExport)
            {
                if (faceName == FeFaceName.S1) faceKey = "P2";
                else if (faceName == FeFaceName.S2) faceKey = "P1";
            }
            else if (faceName == FeFaceName.S2) magnitude *= -1;
        }
        public string OpTypeString()
        {
            if (_opType == OpTypeEnum.None) return "";
            else if (_opType == OpTypeEnum.New) return ", op=New";
            else if (_opType == OpTypeEnum.Mod) return ", op=Mod";
            else throw new NotSupportedException();
        }
        public override string GetKeywordString()
        {
            return "";
        }
        public override string GetDataString()
        {
            return "";
        }
    }
}