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
using System.IO;
using System.Runtime.InteropServices;

namespace CadKernel
{
    // The files of the geometry kernel worker's command CAD_OPERATION: the request "PMXCADRQ" C# writes and the result
    // "PMXCADOP" the worker writes, both written and read by cadNative (cad_native_operations.h, operations API 1) so
    // that each format has one implementation. A request is turned into the native one through the tables below - the
    // kind, the input roles, the parameter keys, the import form - for every kind alike, so a request of any kind is
    // sent once it carries what its command needs. A request the worker cannot be given as it is (a key it does not
    // know, a division by another count than the split count, a "Source file" line of a split tool definition that
    // names no tool source input exactly) is refused with an exception, and the caller makes the operation another way.
    // The history of an operation is asked for in one place, RequestsHistory. A result is copied whole into
    // managed objects before the native result is released, and the block of every part of every output is read and
    // checked before the first part is copied, so a damaged result is refused before anything of it is used
    public static class CadOperationPackage
    {
        // Variables                                                                                                                
        private const string VersionFunctionName = "cadn_op_get_api_version";
        private const string InPlaceBrepFileName = "geometry.brep";
        private const string ToolSourceBrepFileName = "splitSource";
        private const string SourceFileLinePrefix = "Source file:";
        private static readonly Dictionary<CadOperationKindEnum, int> _operations =
            new Dictionary<CadOperationKindEnum, int>
            {
                { CadOperationKindEnum.Transform, CadNativeMethods.CADN_OP_TRANSFORM },
                { CadOperationKindEnum.ReverseFaces, CadNativeMethods.CADN_OP_REVERSE_FACES },
                { CadOperationKindEnum.ConvertShellToSolid, CadNativeMethods.CADN_OP_SHELL_TO_SOLID },
                { CadOperationKindEnum.ConvertSolidToShell, CadNativeMethods.CADN_OP_SOLID_TO_SHELL },
                { CadOperationKindEnum.OffsetFaces, CadNativeMethods.CADN_OP_OFFSET_FACES },
                { CadOperationKindEnum.SplitFaceTwoPoints, CadNativeMethods.CADN_OP_SPLIT_FACE_TWO_POINTS },
                { CadOperationKindEnum.Split, CadNativeMethods.CADN_OP_SPLIT },
                { CadOperationKindEnum.SplitPreview, CadNativeMethods.CADN_OP_SPLIT_PREVIEW },
                { CadOperationKindEnum.Defeature, CadNativeMethods.CADN_OP_DEFEATURE },
                { CadOperationKindEnum.DefeatureCompound, CadNativeMethods.CADN_OP_DEFEATURE_COMPOUND },
                { CadOperationKindEnum.FuseFaces, CadNativeMethods.CADN_OP_FUSE_FACES },
                { CadOperationKindEnum.Repair, CadNativeMethods.CADN_OP_REPAIR },
                { CadOperationKindEnum.RepairPreview, CadNativeMethods.CADN_OP_REPAIR_PREVIEW },
                { CadOperationKindEnum.SplitClosedFaces, CadNativeMethods.CADN_OP_SPLIT_CLOSED_FACES },
                { CadOperationKindEnum.RemoveFaces, CadNativeMethods.CADN_OP_REMOVE_FACES },
                { CadOperationKindEnum.RemoveCompoundFaces, CadNativeMethods.CADN_OP_REMOVE_COMPOUND_FACES },
                { CadOperationKindEnum.RemoveSolids, CadNativeMethods.CADN_OP_REMOVE_SOLIDS },
                { CadOperationKindEnum.MergeSolids, CadNativeMethods.CADN_OP_MERGE_SOLIDS },
                { CadOperationKindEnum.Compound, CadNativeMethods.CADN_OP_COMPOUND },
                { CadOperationKindEnum.SaveAsStep, CadNativeMethods.CADN_OP_SAVE_STEP },
                { CadOperationKindEnum.StepAssembly, CadNativeMethods.CADN_OP_STEP_ASSEMBLY },
                { CadOperationKindEnum.BrepAssembly, CadNativeMethods.CADN_OP_ASSEMBLY },
                { CadOperationKindEnum.Import, CadNativeMethods.CADN_OP_IMPORT }
            };
        private static readonly Dictionary<CadOperationKindEnum, string> _commandNames =
            new Dictionary<CadOperationKindEnum, string>
            {
                { CadOperationKindEnum.Transform, "BREP_TRANSFORM" },
                { CadOperationKindEnum.ReverseFaces, "BREP_REVERSE_FACES" },
                { CadOperationKindEnum.ConvertShellToSolid, "BREP_CONVERT_SHELL_TO_SOLID" },
                { CadOperationKindEnum.ConvertSolidToShell, "BREP_CONVERT_SOLID_TO_SHELL" },
                { CadOperationKindEnum.OffsetFaces, "BREP_OFFSET_FACES" },
                { CadOperationKindEnum.SplitFaceTwoPoints, "BREP_SPLIT_A_FACE_USING_TWO_POINTS" },
                { CadOperationKindEnum.Split, "BREP_SPLIT" },
                { CadOperationKindEnum.SplitPreview, "BREP_SPLIT_PREVIEW" },
                { CadOperationKindEnum.Defeature, "BREP_DEFEATURE" },
                { CadOperationKindEnum.DefeatureCompound, "BREP_DEFEATURE_COMPOUND" },
                { CadOperationKindEnum.FuseFaces, "BREP_FUSE_FACES" },
                { CadOperationKindEnum.Repair, "BREP_REPAIR" },
                { CadOperationKindEnum.RepairPreview, "BREP_REPAIR_PREVIEW" },
                { CadOperationKindEnum.SplitClosedFaces, "BREP_SPLIT_CLOSED_FACES" },
                { CadOperationKindEnum.RemoveFaces, "BREP_REMOVE_FACES" },
                { CadOperationKindEnum.RemoveCompoundFaces, "BREP_REMOVE_COMPOUND_FACES" },
                { CadOperationKindEnum.RemoveSolids, "BREP_REMOVE_SOLIDS" },
                { CadOperationKindEnum.MergeSolids, "BREP_MERGE_SOLIDS" },
                { CadOperationKindEnum.Compound, "BREP_COMPOUND" },
                { CadOperationKindEnum.SaveAsStep, "SAVE_BREP_AS_STEP" },
                { CadOperationKindEnum.StepAssembly, "STEP_ASSEMBLY" },
                { CadOperationKindEnum.BrepAssembly, "BREP_ASSEMBLY" },
                { CadOperationKindEnum.Import, "BREP_VISUALIZATION" }
            };
        private static readonly Dictionary<string, int> _keys = new Dictionary<string, int>
        {
            { CadOperationRequest.FaceIdsKey, CadNativeMethods.CADN_KEY_IDS },
            { CadOperationRequest.IdsKey, CadNativeMethods.CADN_KEY_IDS },
            { CadOperationRequest.FaceGroupsKey, CadNativeMethods.CADN_KEY_FACE_GROUPS },
            { CadOperationRequest.OffsetKey, CadNativeMethods.CADN_KEY_OFFSET },
            { CadOperationRequest.RepairOptionsKey, CadNativeMethods.CADN_KEY_REPAIR_OPTIONS },
            { CadOperationRequest.ToleranceKey, CadNativeMethods.CADN_KEY_TOLERANCE },
            { CadOperationRequest.NumOfSplitFacesKey, CadNativeMethods.CADN_KEY_NUM_OF_SPLIT_FACES },
            { CadOperationRequest.TransformDefinitionKey, CadNativeMethods.CADN_KEY_TRANSFORM_DEFINITION },
            { CadOperationRequest.TwoPointsFaceKey, CadNativeMethods.CADN_KEY_TWO_POINTS_FACE },
            { CadOperationRequest.TwoPointsKey, CadNativeMethods.CADN_KEY_TWO_POINTS },
            { CadOperationRequest.SplitToolDefinitionKey, CadNativeMethods.CADN_KEY_SPLIT_TOOL_DEFINITION },
            { CadOperationRequest.ToolTypeKey, CadNativeMethods.CADN_KEY_TOOL_TYPE },
            { CadOperationRequest.SplitTargetKey, CadNativeMethods.CADN_KEY_SPLIT_TARGET },
            { CadOperationRequest.FuzzyValueKey, CadNativeMethods.CADN_KEY_FUZZY_VALUE },
            { CadOperationRequest.ToolOffsetKey, CadNativeMethods.CADN_KEY_TOOL_OFFSET },
            { CadOperationRequest.ExtentKey, CadNativeMethods.CADN_KEY_EXTENT },
            { CadOperationRequest.PlaneOriginKey, CadNativeMethods.CADN_KEY_PLANE_ORIGIN },
            { CadOperationRequest.PlaneNormalKey, CadNativeMethods.CADN_KEY_PLANE_NORMAL },
            { CadOperationRequest.Point1Key, CadNativeMethods.CADN_KEY_POINT_1 },
            { CadOperationRequest.Point2Key, CadNativeMethods.CADN_KEY_POINT_2 },
            { CadOperationRequest.ExtrusionOffsetKey, CadNativeMethods.CADN_KEY_EXTRUSION_OFFSET },
            { CadOperationRequest.ExtrusionVectorKey, CadNativeMethods.CADN_KEY_EXTRUSION_VECTOR },
            { CadOperationRequest.SplitSolidIdsKey, CadNativeMethods.CADN_KEY_SOLID_IDS },
            { CadOperationRequest.ToolFaceGroupsKey, CadNativeMethods.CADN_KEY_TOOL_FACE_GROUPS },
            { CadOperationRequest.ToolEdgeGroupsKey, CadNativeMethods.CADN_KEY_TOOL_EDGE_GROUPS },
            { CadOperationRequest.TargetFaceGroupsKey, CadNativeMethods.CADN_KEY_TARGET_FACE_GROUPS },
            { CadOperationRequest.OutputNameKey, CadNativeMethods.CADN_KEY_OUTPUT_NAME },
            { CadOperationRequest.DividedNameKey, CadNativeMethods.CADN_KEY_DIVIDED_NAME },
            { CadOperationRequest.TargetFileKey, CadNativeMethods.CADN_KEY_TARGET_FILE }
        };
        private static readonly Dictionary<CadOperationArrayEnum, int> _arrays = new Dictionary<CadOperationArrayEnum, int>
        {
            { CadOperationArrayEnum.SplitOrigins, CadNativeMethods.CADN_OP_ARRAY_SPLIT_ORIGINS },
            { CadOperationArrayEnum.CompoundOriginOffsets, CadNativeMethods.CADN_OP_ARRAY_COMPOUND_ORIGIN_OFFSETS },
            { CadOperationArrayEnum.CompoundOrigins, CadNativeMethods.CADN_OP_ARRAY_COMPOUND_ORIGINS },
            { CadOperationArrayEnum.PiecesCount, CadNativeMethods.CADN_OP_ARRAY_PIECES },
            { CadOperationArrayEnum.OpenedSolids, CadNativeMethods.CADN_OP_ARRAY_OPENED },
            { CadOperationArrayEnum.RemovedSolids, CadNativeMethods.CADN_OP_ARRAY_REMOVED },
            { CadOperationArrayEnum.InputBodyCounts, CadNativeMethods.CADN_OP_ARRAY_INPUT_BODY_COUNTS },
            { CadOperationArrayEnum.RemovedRepeatedSolids, CadNativeMethods.CADN_OP_ARRAY_REMOVED_REPEATED_SOLIDS }
        };


        // Properties                                                                                                               
        // The library is loaded and has the operations of version OperationsApiVersion
        public static bool IsAvailable
        {
            get
            {
                if (!CadNativeLibrary.HasExport(VersionFunctionName)) return false;
                try
                {
                    return CadNativeMethods.cadn_op_get_api_version() == CadNativeMethods.OperationsApiVersion;
                }
                catch (EntryPointNotFoundException)
                {
                    return false;
                }
            }
        }


        // Methods                                                                                                                  
        // The NetGenMesher command the operation replaces, for the messages
        public static string GetCommandName(CadOperationKindEnum kind)
        {
            string name;
            return _commandNames.TryGetValue(kind, out name) ? name : kind.ToString();
        }
        public static void WriteRequest(CadOperationRequest request, string fileName)
        {
            WriteRequest(request, fileName, null);
        }
        // workDirectory names the one shape of an in-place command as the processes name it (geometry.brep there), so
        // the text the worker prints names the files today's processes name; null leaves the worker's default names
        public static void WriteRequest(CadOperationRequest request, string fileName, string workDirectory)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            CheckAvailable();
            int operation;
            if (!_operations.TryGetValue(request.Kind, out operation))
                throw Refused(request, "the worker has no operation " + request.Kind);
            CadNativeMethods.cadn_op_follow_up followUp = CreateFollowUp(request);
            //
            IntPtr handle = IntPtr.Zero;
            try
            {
                CadMarshal.Check(CadNativeMethods.cadn_op_request_create(operation, out handle));
                AddInputs(handle, request, workDirectory);
                SetParameters(handle, request);
                // The worker prints the text of the commands the moment it is made, as the processes did, so it is
                // shown while the worker runs and up to a fault; the text kept in the result is not shown again
                int[] streamLog = new int[] { 1 };
                CadMarshal.Check(CadNativeMethods.cadn_op_request_set_ints(handle, CadNativeMethods.CADN_KEY_STREAM_LOG,
                                                                           streamLog, streamLog.Length));
                if (request.Transform != null)
                {
                    CadNativeMethods.cadn_transform transform = CadShape.ToNative(request.Transform);
                    CadMarshal.Check(CadNativeMethods.cadn_op_request_set_transform(handle, ref transform));
                }
                CadMarshal.Check(CadNativeMethods.cadn_op_request_set_follow_up(handle, ref followUp));
                CadMarshal.Check(CadNativeMethods.cadn_op_request_write(handle, CadMarshal.ToUtf8(fileName)));
            }
            finally
            {
                if (handle != IntPtr.Zero) CadNativeMethods.cadn_op_request_release(handle);
            }
        }
        public static CadOperationResult ReadResult(string fileName)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            CheckAvailable();
            //
            IntPtr handle = IntPtr.Zero;
            try
            {
                CadMarshal.Check(CadNativeMethods.cadn_op_result_read(CadMarshal.ToUtf8(fileName), out handle));
                CadNativeMethods.cadn_op_result_info info;
                CadMarshal.Check(CadNativeMethods.cadn_op_result_get_info(handle, out info));
                CadStatusEnum status = (CadStatusEnum)info.status;
                string error = CadMarshal.FromUtf8(info.error);
                // A fault in the worker ends it without a result, so another status is not the command's own failure
                if (status != CadStatusEnum.Ok && status != CadStatusEnum.OperationFailed)
                    throw new CadKernelException(CadStatusEnum.File, "The result of the operation has the status " +
                                                 status + ": " + error);
                //
                CadLogLevelEnum[] logLevels;
                string[] log = ReadLog(handle, info.num_of_log_entries, out logLevels);
                if (status == CadStatusEnum.OperationFailed)
                    return new CadOperationResult(status, false, error, log, logLevels, null, null, null, null, null);
                //
                CadOperationOutput[] outputs = ReadOutputs(handle, info.num_of_outputs);
                Dictionary<CadOperationArrayEnum, int[]> arrays = ReadArrays(handle);
                double[][][] previewPolylines = null;
                double[][] previewPoints = null;
                if (info.has_preview != 0) ReadPreview(handle, out previewPolylines, out previewPoints);
                CadOperationHistory[] history = ReadHistory(handle);
                return new CadOperationResult(status, false, null, log, logLevels, outputs, arrays, previewPolylines,
                                              previewPoints, history);
            }
            finally
            {
                if (handle != IntPtr.Zero) CadNativeMethods.cadn_op_result_release(handle);
            }
        }
        private static void CheckAvailable()
        {
            CadNativeLibrary.EnsureLoaded();
            if (!IsAvailable)
                throw new CadKernelException(CadStatusEnum.NotImplemented, "The geometry kernel library has no " +
                                             "operations of version " + CadNativeMethods.OperationsApiVersion + ": " +
                                             CadNativeLibrary.LibraryPath);
        }
        private static CadKernelException Refused(CadOperationRequest request, string reason)
        {
            return new CadKernelException(CadStatusEnum.InvalidArgument, "The operation " + request.Kind +
                                          " cannot be given to the geometry kernel worker: " + reason + ".");
        }
        // Request
        private static CadNativeMethods.cadn_op_follow_up CreateFollowUp(CadOperationRequest request)
        {
            if (request.VisParameters == null) throw Refused(request, "it has no visualization parameters");
            int numOfSplitFaces = Math.Max(1, request.NumOfAutomaticSplitFaces);
            // The worker divides with the split count; a division by another count cannot be sent
            if (request.DivideAfter > 1 && request.DivideAfter != numOfSplitFaces)
                throw Refused(request, "it divides by " + request.DivideAfter + " faces, the split count is " +
                                       numOfSplitFaces);
            CadImportFormEnum importForm = request.ImportForm;
            CadNativeMethods.cadn_op_follow_up followUp = new CadNativeMethods.cadn_op_follow_up();
            followUp.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_op_follow_up>();
            followUp.num_of_split_faces = numOfSplitFaces;
            followUp.divide_after = request.DivideAfter > 1 ? 1 : 0;
            followUp.import_form = GetNativeImportForm(request);
            // The pieces and the files of opened solids are parts, as ImportBrepPartFile imports them
            CadImportFormEnum secondaryForm = request.SecondaryImportForm;
            if (secondaryForm == CadImportFormEnum.None && (request.Kind == CadOperationKindEnum.RemoveFaces ||
                                                            request.Kind == CadOperationKindEnum.RemoveCompoundFaces))
                secondaryForm = CadImportFormEnum.Part;
            if (secondaryForm != CadImportFormEnum.None && secondaryForm != CadImportFormEnum.Part)
                throw Refused(request, "the worker imports a piece as a part only, not as " + secondaryForm);
            followUp.secondary_import_form = secondaryForm == CadImportFormEnum.Part ? CadNativeMethods.CADN_IMPORT_PART :
                                                                                       CadNativeMethods.CADN_IMPORT_NONE;
            // The replace of a split part decides by the counts of the visualization, which the worker gives only when
            // asked
            followUp.count_bodies = request.CountBodies || importForm == CadImportFormEnum.SurfaceReplace ||
                                    importForm == CadImportFormEnum.BySolidCount ? 1 : 0;
            followUp.count_input_bodies = request.CountInputBodies ? 1 : 0;
            followUp.want_history = RequestsHistory(request) ? CadNativeMethods.CADN_OP_WANT_HISTORY : 0;
            followUp.vis = CadShape.ToNative(request.VisParameters);
            return followUp;
        }
        // Nothing in PrePoMax reads the history of an operation yet, and it costs about as much as the operation on a
        // large shape, inside the one time limit of the worker
        private static bool RequestsHistory(CadOperationRequest request)
        {
            return false;
        }
        private static int GetNativeImportForm(CadOperationRequest request)
        {
            switch (request.ImportForm)
            {
                case CadImportFormEnum.None: return CadNativeMethods.CADN_IMPORT_NONE;
                case CadImportFormEnum.Part: return CadNativeMethods.CADN_IMPORT_PART;
                case CadImportFormEnum.Compound: return CadNativeMethods.CADN_IMPORT_COMPOUND;
                case CadImportFormEnum.BySolidCount: return CadNativeMethods.CADN_IMPORT_AUTO;
                case CadImportFormEnum.PartsOfAssembly: return CadNativeMethods.CADN_IMPORT_PARTS_OF_ASSEMBLY;
                case CadImportFormEnum.KeptSolids: return CadNativeMethods.CADN_IMPORT_KEPT_SOLIDS;
                // The worker has no form of its own for it: the counts and a part, or a compound for a compound input
                case CadImportFormEnum.SurfaceReplace:
                    return request.InputIsCompound ? CadNativeMethods.CADN_IMPORT_COMPOUND :
                                                     CadNativeMethods.CADN_IMPORT_PART;
                default: throw Refused(request, "the worker has no import form " + request.ImportForm);
            }
        }
        // A member of a compound or an assembly is a shape input of the worker: its input role 2 is a definition file
        private static void AddInputs(IntPtr handle, CadOperationRequest request, string workDirectory)
        {
            int numOfShapes = 0;
            foreach (CadOperationInput input in request.Inputs)
            {
                if (input.Role != CadOperationInputRoleEnum.ToolSource) numOfShapes++;
            }
            CadOperationParameter toolDefinition = request.GetParameter(CadOperationRequest.SplitToolDefinitionKey);
            bool hasToolDefinition = toolDefinition != null;
            HashSet<string> toolSourceNames = new HashSet<string>(StringComparer.Ordinal);
            int numOfToolSources = 0;
            int numOfShapeInputs = 0;
            foreach (CadOperationInput input in request.Inputs)
            {
                int role;
                if (input.Role == CadOperationInputRoleEnum.Shape || input.Role == CadOperationInputRoleEnum.CompoundMember)
                    role = CadNativeMethods.CADN_INPUT_SHAPE;
                else if (input.Role == CadOperationInputRoleEnum.ToolSource) role = CadNativeMethods.CADN_INPUT_TOOL_SOURCE;
                else throw Refused(request, "the worker has no input role " + input.Role);
                //
                // The names the processes give the files today: geometry.brep for the one shape of an in-place command,
                // splitSource<k>.brep for the k-th source of a split tool, as its "Source file" line names it. The
                // members of a compound or an assembly are written to random names today; they are named
                // geometry_000k.brep, since the worker refuses two inputs of one name with different texts
                string name = input.Name;
                if (role == CadNativeMethods.CADN_INPUT_TOOL_SOURCE) numOfToolSources++;
                else numOfShapeInputs++;
                if (name == null && role == CadNativeMethods.CADN_INPUT_SHAPE)
                {
                    name = numOfShapes == 1 ? InPlaceBrepFileName :
                                              Path.GetFileNameWithoutExtension(InPlaceBrepFileName) + "_" +
                                              numOfShapeInputs.ToString("0000") + Path.GetExtension(InPlaceBrepFileName);
                    if (workDirectory != null) name = Path.Combine(workDirectory, name);
                }
                if (name == null && role == CadNativeMethods.CADN_INPUT_TOOL_SOURCE && workDirectory != null)
                    name = Path.Combine(workDirectory, ToolSourceBrepFileName + numOfToolSources + ".brep");
                if (name == null && role == CadNativeMethods.CADN_INPUT_TOOL_SOURCE && hasToolDefinition)
                    throw Refused(request, "a source of the split tool has no name for the tool definition to find");
                if (name != null && role == CadNativeMethods.CADN_INPUT_TOOL_SOURCE) toolSourceNames.Add(name);
                //
                byte[] brepText = CadMarshal.ToUtf8(input.BrepText);
                CadMarshal.Check(CadNativeMethods.cadn_op_request_add_input(handle, role, input.Key,
                                                                            name == null ? null : CadMarshal.ToUtf8(name),
                                                                            brepText, brepText.Length - 1, null, 0));
            }
            if (hasToolDefinition) CheckToolSourceNames(request, toolDefinition.Text, toolSourceNames);
        }
        // The worker finds a source of the split tool by exactly the path its "Source file" line names
        private static void CheckToolSourceNames(CadOperationRequest request, string toolDefinition,
                                                 HashSet<string> toolSourceNames)
        {
            if (toolDefinition == null) return;
            foreach (string line in toolDefinition.Split('\n'))
            {
                string trimmed = line.TrimEnd('\r');
                if (!trimmed.StartsWith(SourceFileLinePrefix, StringComparison.Ordinal)) continue;
                string fileName = trimmed.Substring(SourceFileLinePrefix.Length).Trim();
                if (!toolSourceNames.Contains(fileName))
                    throw Refused(request, "the source file " + fileName + " of the split tool is no input of the " +
                                           "request");
            }
        }
        // The transform travels as the structure (its doubles bit exact); its definition text is the same transform
        private static void SetParameters(IntPtr handle, CadOperationRequest request)
        {
            foreach (CadOperationParameter parameter in request.Parameters)
            {
                if (request.Transform != null && (parameter.Key == CadOperationRequest.TransformDefinitionKey ||
                                                  parameter.Key == CadOperationRequest.TransformKey)) continue;
                int key;
                if (parameter.Key == null || !_keys.TryGetValue(parameter.Key, out key))
                    throw Refused(request, "the worker has no parameter " + parameter.Key);
                //
                if (parameter.Ints != null)
                    CadMarshal.Check(CadNativeMethods.cadn_op_request_set_ints(handle, key, parameter.Ints,
                                                                               parameter.Ints.Length));
                else if (parameter.Reals != null)
                    CadMarshal.Check(CadNativeMethods.cadn_op_request_set_reals(handle, key, parameter.Reals,
                                                                                parameter.Reals.Length));
                else
                {
                    byte[] text = CadMarshal.ToUtf8(parameter.Text ?? "");
                    CadMarshal.Check(CadNativeMethods.cadn_op_request_set_text(handle, key, text, text.Length - 1));
                }
            }
        }
        // Result
        private static string[] ReadLog(IntPtr handle, int count, out CadLogLevelEnum[] levels)
        {
            string[] log = new string[Math.Max(count, 0)];
            levels = new CadLogLevelEnum[log.Length];
            for (int i = 0; i < log.Length; i++)
            {
                int level;
                IntPtr text;
                long length;
                CadMarshal.Check(CadNativeMethods.cadn_op_result_get_log_entry(handle, i, out level, out text, out length));
                log[i] = CadMarshal.FromUtf8(text, length);
                levels[i] = (CadLogLevelEnum)level;
            }
            return log;
        }
        private static CadOperationOutput[] ReadOutputs(IntPtr handle, int count)
        {
            CadNativeMethods.cadn_op_output_info[] infos = new CadNativeMethods.cadn_op_output_info[Math.Max(count, 0)];
            for (int i = 0; i < infos.Length; i++)
                CadMarshal.Check(CadNativeMethods.cadn_op_result_get_output(handle, i, out infos[i]));
            // Every block of every output first: a damaged one refuses the whole result before a part is copied
            for (int i = 0; i < infos.Length; i++)
            {
                if (infos[i].parts == IntPtr.Zero) continue;
                using (CadAssembly assembly = CadAssembly.FromResultParts(infos[i].parts))
                {
                    string damagedPart = assembly.VerifyParts();
                    if (damagedPart != null)
                        throw new CadKernelException(CadStatusEnum.File, "A part of output " + (i + 1) + " of the " +
                                                     "result is damaged, " + damagedPart);
                }
            }
            //
            List<CadOperationOutput> outputs = new List<CadOperationOutput>();
            for (int i = 0; i < infos.Length; i++)
            {
                CadNativeMethods.cadn_op_output_info info = infos[i];
                if (info.role < CadNativeMethods.CADN_OUTPUT_RESULT || info.role > CadNativeMethods.CADN_OUTPUT_OPENED_SOLID)
                    throw new CadKernelException(CadStatusEnum.File, "Output " + (i + 1) + " of the result has the " +
                                                 "role " + info.role + ".");
                CadPartData[] parts = new CadPartData[0];
                if (info.parts != IntPtr.Zero)
                {
                    using (CadAssembly assembly = CadAssembly.FromResultParts(info.parts))
                    {
                        parts = new CadPartData[assembly.GetPartCount()];
                        for (int j = 0; j < parts.Length; j++) parts[j] = assembly.GetPartAndUnload(j);
                    }
                }
                if (info.import_form == CadNativeMethods.CADN_IMPORT_PARTS_OF_ASSEMBLY)
                {
                    outputs.AddRange(CreatePieceOutputs(parts));
                    continue;
                }
                string brepText = CadMarshal.FromUtf8(info.brep_text, info.brep_text_length);
                int numOfSolids = info.num_of_solids;
                int numOfShells = info.num_of_shells;
                // The processes count the bodies of every part they visualize
                if (numOfSolids < 0 && info.import_form == CadNativeMethods.CADN_IMPORT_PART && parts.Length == 1)
                    CountBodies(parts[0].VisData, out numOfSolids, out numOfShells);
                outputs.Add(new CadOperationOutput((CadOperationOutputRoleEnum)info.role, info.index, info.source_solid,
                                                   info.divided, brepText, numOfSolids, numOfShells, parts));
            }
            return outputs.ToArray();
        }
        // The worker gives one output with the compound and its sub parts; the processes split the file to one part
        // file per body and import each as a part, piece k the k-th in the order of the names of the files
        private static CadOperationOutput[] CreatePieceOutputs(CadPartData[] parts)
        {
            List<CadPartData> subParts = new List<CadPartData>();
            for (int i = 1; i < parts.Length; i++) subParts.Add(parts[i]);
            subParts.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.LegacyName + ".brep",
                                                                             b.LegacyName + ".brep"));
            CadOperationOutput[] outputs = new CadOperationOutput[subParts.Count];
            for (int i = 0; i < outputs.Length; i++)
            {
                CadPartData subPart = subParts[i];
                int numOfSolids;
                int numOfShells;
                CountBodies(subPart.VisData, out numOfSolids, out numOfShells);
                CadPartKindEnum kind;
                if (subPart.Kind == CadPartKindEnum.CompoundSolid) kind = CadPartKindEnum.Solid;
                else if (subPart.Kind == CadPartKindEnum.CompoundShell) kind = CadPartKindEnum.Shell;
                else kind = numOfSolids > 0 ? CadPartKindEnum.Solid : CadPartKindEnum.Shell;
                CadPartData part = new CadPartData(kind, 0, "part", -1, subPart.Status, subPart.BrepText,
                                                   subPart.CompanionText, subPart.VisData, subPart.Error);
                outputs[i] = new CadOperationOutput(CadOperationOutputRoleEnum.Piece, i + 1, 0, -1, subPart.BrepText,
                                                    numOfSolids, numOfShells, new CadPartData[] { part });
            }
            return outputs;
        }
        // The "Number of solids:" and "Number of shells:" lines of the visualization, -1 when it failed
        private static void CountBodies(CadVisData visData, out int numOfSolids, out int numOfShells)
        {
            numOfSolids = -1;
            numOfShells = -1;
            if (visData == null || visData.GeometryText == null) return;
            const string solidsPrefix = "Number of solids:";
            const string shellsPrefix = "Number of shells:";
            int value;
            foreach (string line in visData.GeometryText.Split('\n'))
            {
                string trimmed = line.TrimEnd('\r');
                if (numOfSolids < 0 && trimmed.StartsWith(solidsPrefix, StringComparison.Ordinal) &&
                    int.TryParse(trimmed.Substring(solidsPrefix.Length).Trim(), out value)) numOfSolids = value;
                else if (numOfShells < 0 && trimmed.StartsWith(shellsPrefix, StringComparison.Ordinal) &&
                         int.TryParse(trimmed.Substring(shellsPrefix.Length).Trim(), out value)) numOfShells = value;
                if (numOfSolids >= 0 && numOfShells >= 0) return;
            }
        }
        // An array the operation did not give is left out, as the processes write no side file then
        private static Dictionary<CadOperationArrayEnum, int[]> ReadArrays(IntPtr handle)
        {
            Dictionary<CadOperationArrayEnum, int[]> arrays = new Dictionary<CadOperationArrayEnum, int[]>();
            foreach (KeyValuePair<CadOperationArrayEnum, int> entry in _arrays)
            {
                IntPtr values;
                long count;
                CadMarshal.Check(CadNativeMethods.cadn_op_result_get_array(handle, entry.Value, out values, out count));
                if (count <= 0 && values == IntPtr.Zero) continue;
                arrays[entry.Key] = CadMarshal.ToIntArray(values, count, "values of an array");
            }
            return arrays;
        }
        private static void ReadPreview(IntPtr handle, out double[][][] polylines, out double[][] points)
        {
            CadNativeMethods.cadn_op_preview preview;
            CadMarshal.Check(CadNativeMethods.cadn_op_result_get_preview(handle, out preview));
            int[] lengths = CadMarshal.ToIntArray(preview.polyline_lengths, preview.num_of_polylines, "polyline lengths");
            double[] coordinates = CadMarshal.ToDoubleArray(preview.points, preview.num_of_points * 3, "preview points");
            polylines = new double[lengths.Length][][];
            long next = 0;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (lengths[i] < 0 || next + lengths[i] > preview.num_of_points)
                    throw new CadKernelException(CadStatusEnum.File, "The preview of the result has a polyline of " +
                                                 lengths[i] + " points beyond its " + preview.num_of_points + ".");
                polylines[i] = new double[lengths[i]][];
                for (int j = 0; j < lengths[i]; j++, next++)
                    polylines[i][j] = new double[] { coordinates[3 * next], coordinates[3 * next + 1],
                                                     coordinates[3 * next + 2] };
            }
            double[] vertices = CadMarshal.ToDoubleArray(preview.vertices, (long)preview.num_of_vertices * 3,
                                                         "preview vertices");
            points = new double[vertices.Length / 3][];
            for (int i = 0; i < points.Length; i++)
                points[i] = new double[] { vertices[3 * i], vertices[3 * i + 1], vertices[3 * i + 2] };
        }
        private static CadOperationHistory[] ReadHistory(IntPtr handle)
        {
            int count;
            CadMarshal.Check(CadNativeMethods.cadn_op_result_get_history_count(handle, out count));
            CadOperationHistory[] history = new CadOperationHistory[Math.Max(count, 0)];
            for (int i = 0; i < history.Length; i++)
            {
                CadNativeMethods.cadn_op_history table;
                CadMarshal.Check(CadNativeMethods.cadn_op_result_get_history(handle, i, out table));
                int[] offsets = table.num_of_old_ids == 0 && table.offsets == IntPtr.Zero ? new int[] { 0 } :
                                CadMarshal.ToIntArray(table.offsets, (long)table.num_of_old_ids + 1, "history offsets");
                int[] newIds = CadMarshal.ToIntArray(table.new_ids, offsets[offsets.Length - 1], "history ids");
                int[] states = CadMarshal.ToIntArray(table.states, table.num_of_old_ids, "history states");
                int[] generatedIds = CadMarshal.ToIntArray(table.generated_ids, table.num_of_generated,
                                                           "generated ids");
                history[i] = new CadOperationHistory(table.input, table.output, (CadEntityKindEnum)table.kind,
                                                     (CadOperationHistoryCompletenessEnum)table.completeness, offsets,
                                                     newIds, states, generatedIds);
            }
            return history;
        }
    }
}
