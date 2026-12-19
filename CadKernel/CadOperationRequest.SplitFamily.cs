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

namespace CadKernel
{
    // The requests of the split family: split by a tool and its preview, split a face by two points, split the closed
    // faces, fuse faces, repair and its preview
    public partial class CadOperationRequest
    {
        // Variables
        public const string SplitToolDefinitionKey = "split_tool_definition";
        public const string SplitFacesCountKey = "num_of_split_faces";
        public const string FusedFaceGroupsKey = "face_groups";
        public const string RepairOptionsKey = "repair_options";
        public const string RepairToleranceKey = "tolerance";
        public const string TwoPointsFaceKey = "two_points_face";
        public const string TwoPointsKey = "two_points";


        // Static methods
        // BREP_SPLIT or BREP_SPLIT_PREVIEW with the text of the split tool file. Its "Source file" lines name the files the
        // tool sources are written to, which are given in their order, each with the part id it was taken from as its key
        public static CadOperationRequest CreateSplit(string jobName, string brepText, string toolDefinition,
                                                      IEnumerable<KeyValuePair<int, string>> toolSources, bool preview,
                                                      CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                      CadVisParameters visParameters)
        {
            if (toolDefinition == null) throw new ArgumentNullException(nameof(toolDefinition));
            CadOperationKindEnum kind = preview ? CadOperationKindEnum.SplitPreview : CadOperationKindEnum.Split;
            CadOperationRequest request = new CadOperationRequest(kind, jobName, importForm, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            if (toolSources != null)
            {
                foreach (var toolSource in toolSources)
                    request.AddInput(CadOperationInputRoleEnum.ToolSource, toolSource.Key, toolSource.Value);
            }
            request.SetText(SplitToolDefinitionKey, toolDefinition);
            request.Preview = preview;
            return request;
        }
        // BREP_SPLIT_A_FACE_USING_TWO_POINTS of the face with the 1-based id, by the points x1 y1 z1 x2 y2 z2
        public static CadOperationRequest CreateSplitFaceTwoPoints(string jobName, string brepText, int faceId,
                                                                   double[] points, CadImportFormEnum importForm,
                                                                   int numOfAutomaticSplitFaces,
                                                                   CadVisParameters visParameters)
        {
            if (points == null || points.Length != 6) throw new ArgumentException("Six coordinates are needed.",
                                                                                  nameof(points));
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.SplitFaceTwoPoints, jobName,
                                                                  importForm, numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(TwoPointsFaceKey, new int[] { faceId });
            request.SetReals(TwoPointsKey, (double[])points.Clone());
            return request;
        }
        // BREP_SPLIT_CLOSED_FACES of every closed face into the number of faces
        public static CadOperationRequest CreateSplitClosedFaces(string jobName, string brepText, int numOfFaces,
                                                                 CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                                 CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.SplitClosedFaces, jobName,
                                                                  importForm, numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(SplitFacesCountKey, new int[] { numOfFaces });
            return request;
        }
        // BREP_FUSE_FACES of the face ids grouped by the solid they are numbered in: the number of groups, then per group
        // the solid, the number of ids and the ids
        public static CadOperationRequest CreateFuseFaces(string jobName, string brepText, IList<int> solidNumbers,
                                                          IList<int[]> faceIds, CadImportFormEnum importForm,
                                                          int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            if (solidNumbers.Count != faceIds.Count) throw new ArgumentException("Every solid needs its face ids.");
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.FuseFaces, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            List<int> groups = new List<int>();
            groups.Add(solidNumbers.Count);
            for (int i = 0; i < solidNumbers.Count; i++)
            {
                groups.Add(solidNumbers[i]);
                groups.Add(faceIds[i].Length);
                groups.AddRange(faceIds[i]);
            }
            request.SetInts(FusedFaceGroupsKey, groups.ToArray());
            return request;
        }
        // BREP_REPAIR or BREP_REPAIR_PREVIEW with the sum of the repair options and the tolerance. The preview divides
        // the closed faces of the repaired shape by the split count, as a repair followed by the division would
        public static CadOperationRequest CreateRepair(string jobName, string brepText, int options, double tolerance,
                                                       bool preview, CadImportFormEnum importForm,
                                                       int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationKindEnum kind = preview ? CadOperationKindEnum.RepairPreview : CadOperationKindEnum.Repair;
            CadOperationRequest request = new CadOperationRequest(kind, jobName, importForm, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(RepairOptionsKey, new int[] { options });
            request.SetReals(RepairToleranceKey, new double[] { tolerance });
            if (preview) request.SetInts(SplitFacesCountKey, new int[] { request.NumOfAutomaticSplitFaces });
            request.Preview = preview;
            return request;
        }
    }
}
