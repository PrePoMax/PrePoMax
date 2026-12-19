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
    // The requests of work package C: defeature a part and a compound, delete faces of a part and of a compound, remove
    // and merge solids of a compound, offset faces, and the import of a text alone. Face groups are what the commands
    // take: the number of groups, then per group the solid the faces are numbered in, the number of faces and the ids
    public partial class CadOperationRequest
    {
        // Variables                                                                                                                
        private int _numOfInputSolids = -1;


        // Properties                                                                                                               
        // The number of solids of the input, which the processes need to know how many solids a deletion of faces of a
        // compound kept; -1 when it is not known (the worker reads it from the text)
        public int NumOfInputSolids { get { return _numOfInputSolids; } set { _numOfInputSolids = value; } }


        // Static methods                                                                                                           
        // BREP_DEFEATURE of the faces with the kernel ids, in the order given; the result is divided again by the
        // split count
        public static CadOperationRequest CreateDefeature(string jobName, string brepText, int[] faceIds,
                                                          CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                          CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.Defeature, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(FaceIdsKey, faceIds);
            request.DivideAfter = request.NumOfAutomaticSplitFaces;
            return request;
        }
        // BREP_DEFEATURE_COMPOUND of the face groups; the result is divided again
        public static CadOperationRequest CreateDefeatureCompound(string jobName, string brepText, int[] faceGroups,
                                                                  CadImportFormEnum importForm,
                                                                  int numOfAutomaticSplitFaces,
                                                                  CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.DefeatureCompound, jobName,
                                                                  importForm, numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(FaceGroupsKey, faceGroups);
            request.DivideAfter = request.NumOfAutomaticSplitFaces;
            return request;
        }
        // BREP_REMOVE_FACES of the face groups: the result and the pieces that no longer touch it
        public static CadOperationRequest CreateRemoveFaces(string jobName, string brepText, int[] faceGroups,
                                                            CadImportFormEnum importForm,
                                                            CadImportFormEnum secondaryImportForm,
                                                            int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.RemoveFaces, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(FaceGroupsKey, faceGroups);
            request.SecondaryImportForm = secondaryImportForm;
            return request;
        }
        // BREP_REMOVE_COMPOUND_FACES of the face groups: the compound of the solids that kept their faces and the files of
        // the solids that were opened
        public static CadOperationRequest CreateRemoveCompoundFaces(string jobName, string brepText, int numOfSolids,
                                                                    int[] faceGroups, bool countBodies,
                                                                    CadImportFormEnum secondaryImportForm,
                                                                    int numOfAutomaticSplitFaces,
                                                                    CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.RemoveCompoundFaces, jobName,
                                                                  CadImportFormEnum.KeptSolids, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(FaceGroupsKey, faceGroups);
            request._numOfInputSolids = numOfSolids;
            request.CountBodies = countBodies;
            request.SecondaryImportForm = secondaryImportForm;
            return request;
        }
        // BREP_REMOVE_SOLIDS of the solids with the 1-based numbers; the text alone
        public static CadOperationRequest CreateRemoveSolids(string jobName, string brepText, int[] solidIds,
                                                             int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.RemoveSolids, jobName,
                                                                  CadImportFormEnum.None, numOfAutomaticSplitFaces,
                                                                  visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(IdsKey, solidIds);
            return request;
        }
        // BREP_MERGE_SOLIDS of the solids with the 1-based numbers
        public static CadOperationRequest CreateMergeSolids(string jobName, string brepText, int[] solidIds,
                                                            CadImportFormEnum importForm, int numOfAutomaticSplitFaces,
                                                            CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.MergeSolids, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetInts(IdsKey, solidIds);
            return request;
        }
        // BREP_OFFSET_FACES of the face groups by the offset
        public static CadOperationRequest CreateOffsetFaces(string jobName, string brepText, double offset,
                                                            int[] faceGroups, CadImportFormEnum importForm,
                                                            int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            CadOperationRequest request = new CadOperationRequest(CadOperationKindEnum.OffsetFaces, jobName, importForm,
                                                                  numOfAutomaticSplitFaces, visParameters);
            request.AddInput(CadOperationInputRoleEnum.Shape, 0, brepText);
            request.SetReals(OffsetKey, new double[] { offset });
            request.SetInts(FaceGroupsKey, faceGroups);
            return request;
        }
        // The face groups as the commands take them, from the solid numbers and the face ids of each
        public static int[] CreateFaceGroups(IList<int> solidNumbers, IList<int[]> faceIds)
        {
            if (solidNumbers.Count != faceIds.Count) throw new ArgumentException("A face group needs its solid number.");
            List<int> values = new List<int>() { solidNumbers.Count };
            for (int i = 0; i < solidNumbers.Count; i++)
            {
                values.Add(solidNumbers[i]);
                values.Add(faceIds[i].Length);
                values.AddRange(faceIds[i]);
            }
            return values.ToArray();
        }
    }
}
