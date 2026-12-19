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
    // The requests of group 1: transform, reverse faces, convert between shells and solids, compound, the exports to
    // STEP and to assemblies, and the text alone for its visualization
    public partial class CadOperationRequest
    {
        // Variables                                                                                                                
        public const string TargetFileKey = "target_file";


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
        // BREP_COMPOUND of the texts in their order, each keyed by the id of its part; the result carries the origins of
        // its solids
        public static CadOperationRequest CreateCompound(string jobName, string[] brepTexts, int[] partIds,
                                                         CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                         CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.Compound, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            AddShapeInputs(request, brepTexts, partIds);
            return request;
        }
        // SAVE_BREP_AS_STEP: the operation writes the STEP file itself and has no output
        public static CadOperationRequest CreateSaveAsStep(string jobName, string brepText, string targetFileName,
                                                           int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.SaveAsStep, jobName,
                                                                  CadImportFormEnum.None, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetText(TargetFileKey, targetFileName);
            return request;
        }
        // STEP_ASSEMBLY, which writes the STEP file itself, or BREP_ASSEMBLY, whose output is the text of the file
        public static CadOperationRequest CreateAssembly(string jobName, string[] brepTexts, int[] partIds, bool step,
                                                         string targetFileName, int numOfAutomaticSplitFaces,
                                                         CadVisParameters visParameters)
        {
            CadOperationKindEnum kind = step ? CadOperationKindEnum.StepAssembly : CadOperationKindEnum.BrepAssembly;
            CadOperationRequest request = new CadOperationRequest(kind, jobName, CadImportFormEnum.None,
                                                                  numOfAutomaticSplitFaces, visParameters);
            AddShapeInputs(request, brepTexts, partIds);
            request.SetText(TargetFileKey, targetFileName);
            return request;
        }
        // No command: the text is the output, for what the import form makes of it
        public static CadOperationRequest CreateImport(string jobName, string brepText, CadImportFormEnum importForm,
                                                       int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.Import, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            return request;
        }
        private static void AddShapeInputs(CadOperationRequest request, string[] brepTexts, int[] partIds)
        {
            if (brepTexts == null) throw new ArgumentNullException(nameof(brepTexts));
            if (partIds == null || partIds.Length != brepTexts.Length)
                throw new ArgumentException("Every text needs the id of its part.", nameof(partIds));
            for (int i = 0; i < brepTexts.Length; i++)
                request.AddInput(CadOperationInputRoleEnum.Shape, partIds[i], brepTexts[i]);
        }
    }
}
