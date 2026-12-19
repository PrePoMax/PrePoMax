// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CadKernel
{
    // The requests of group 1: transform, reverse faces, convert between shells and solids
    public partial class CadOperationRequest
    {
        // Static methods                                                                                                           
        // BREP_TRANSFORM. definition is the text of the transform definition file the command reads
        public static CadOperationRequest CreateTransform(string jobName, string brepText, CadTransform transform,
                                                          string definition, CadImportFormEnum importForm,
                                                          int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            if (transform == null) throw new ArgumentNullException(nameof(transform));
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.Transform, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request._transform = transform;
            request.SetText(TransformDefinitionKey, definition);
            return request;
        }
        // BREP_REVERSE_FACES of the faces with the 1-based ids
        public static CadOperationRequest CreateReverseFaces(string jobName, string brepText, int[] faceIds,
                                                             CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                             CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.ReverseFaces, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(FaceIdsKey, faceIds);
            return request;
        }
        // BREP_CONVERT_SHELL_TO_SOLID or BREP_CONVERT_SOLID_TO_SHELL
        public static CadOperationRequest CreateConvert(string jobName, string brepText, bool toSolid,
                                                        CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                        CadVisParameters visParameters)
        {
            CadOperationKindEnum kind = toSolid ? CadOperationKindEnum.ConvertShellToSolid :
                                                  CadOperationKindEnum.ConvertSolidToShell;
            CadOperationRequest request = new CadOperationRequest(kind, jobName, importForm, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            return request;
        }
    }
}
