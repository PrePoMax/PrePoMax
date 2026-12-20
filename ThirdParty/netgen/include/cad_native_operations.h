/* PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
 *
 * cadNative: the geometry operations of phase 5 as one call - a request in, one result out.
 *
 * A request names one operation (the NetGenMesher command it replaces), the brep texts it works on and its typed
 * parameters, and the follow-up block: what PrePoMax does with the command's output files today - divide the closed
 * faces of the result again (SplitClosedFacesOfBrep), import it as a part (ImportBrepPartFile), as a compound
 * (ImportBrepCompoundPart), by the solid count of its visualization (ReplaceSplitGeometryPart) and so on. The result
 * holds everything PrePoMax reads back today from the files of the chain: the final brep text of every output, the
 * part records with their visualizations (the records of an assembly import, read with the cadn_assembly_ functions),
 * the side files as arrays (.origins, .pieces, .opened, .removed), the preview polylines and points, the solid and
 * shell counts of the visualizations, the text the commands print, and the history of the faces and edges.
 *
 * Identity with the chain of processes: the commands run line by line as NetGenMesher.exe runs them, every file they
 * read or write held in memory as the bytes of the file (brep text through pmxcad::WriteBrepString and
 * pmxcad::ReadBrepString, which are byte for byte BRepTools::Write and BRepTools::Read of a file), and every step of
 * the chain starts from the text the step before would have written: the follow-ups never see a shape in memory.
 *
 * Hosts: NetGenMesher.exe CAD_OPERATION <request file> <result file> <threads> writes the result of a request file
 * (the worker, the default for everything that triangulates, checks, heals or runs a boolean); cadn_op_run runs the
 * same pipeline in the calling process.
 *
 * The functions follow the conventions of cad_native.h: a cadn_status, the last error per thread, handles that are
 * registered numbers, UTF-8 strings, library owned results valid until the object is released.
 */
#ifndef CAD_NATIVE_OPERATIONS_H
#define CAD_NATIVE_OPERATIONS_H

#include "cad_native.h"

#ifdef __cplusplus
extern "C" {
#endif

/* The version of the operations API (this header). It is apart from CADN_API_VERSION, which says the library's
   base API; a library without the operations has no cadn_op_get_api_version. Raised when this header changes
   incompatibly */
#define CADN_OPERATIONS_API_VERSION 1
CADN_API int32_t CADN_CALL cadn_op_get_api_version(void);

typedef struct cadn_op_request_s* cadn_op_request;
typedef struct cadn_op_result_s* cadn_op_result;

/* The operation: the NetGenMesher command it replaces */
typedef enum cadn_operation
{
    CADN_OP_IMPORT = 0,                  /* no command: the text of input 0 is the result, for the follow-ups alone */
    CADN_OP_TRANSFORM = 1,               /* BREP_TRANSFORM */
    CADN_OP_REVERSE_FACES = 2,           /* BREP_REVERSE_FACES */
    CADN_OP_SOLID_TO_SHELL = 3,          /* BREP_CONVERT_SOLID_TO_SHELL */
    CADN_OP_SHELL_TO_SOLID = 4,          /* BREP_CONVERT_SHELL_TO_SOLID */
    CADN_OP_OFFSET_FACES = 5,            /* BREP_OFFSET_FACES */
    CADN_OP_SPLIT = 6,                   /* BREP_SPLIT */
    CADN_OP_SPLIT_PREVIEW = 7,           /* BREP_SPLIT_PREVIEW */
    CADN_OP_SPLIT_FACE_TWO_POINTS = 8,   /* BREP_SPLIT_A_FACE_USING_TWO_POINTS */
    CADN_OP_SPLIT_CLOSED_FACES = 9,      /* BREP_SPLIT_CLOSED_FACES */
    CADN_OP_DEFEATURE = 10,              /* BREP_DEFEATURE */
    CADN_OP_DEFEATURE_COMPOUND = 11,     /* BREP_DEFEATURE_COMPOUND */
    CADN_OP_REMOVE_FACES = 12,           /* BREP_REMOVE_FACES */
    CADN_OP_REMOVE_COMPOUND_FACES = 13,  /* BREP_REMOVE_COMPOUND_FACES */
    CADN_OP_FUSE_FACES = 14,             /* BREP_FUSE_FACES */
    CADN_OP_REPAIR = 15,                 /* BREP_REPAIR */
    CADN_OP_REPAIR_PREVIEW = 16,         /* BREP_REPAIR_PREVIEW */
    CADN_OP_MERGE_SOLIDS = 17,           /* BREP_MERGE_SOLIDS */
    CADN_OP_REMOVE_SOLIDS = 18,          /* BREP_REMOVE_SOLIDS */
    CADN_OP_COMPOUND = 19,               /* BREP_COMPOUND: the inputs in order */
    CADN_OP_ASSEMBLY = 20,               /* BREP_ASSEMBLY: the inputs in order */
    CADN_OP_STEP_ASSEMBLY = 21,          /* STEP_ASSEMBLY: writes CADN_KEY_TARGET_FILE */
    CADN_OP_SAVE_STEP = 22               /* SAVE_BREP_AS_STEP: writes CADN_KEY_TARGET_FILE */
} cadn_operation;

/* The role of an input */
typedef enum cadn_op_input_role
{
    CADN_INPUT_SHAPE = 0,                /* the shape the command reads (BREP_COMPOUND and the assemblies: every one) */
    CADN_INPUT_TOOL_SOURCE = 1,          /* a "Source file" of a split tool, in the order of the source lines */
    CADN_INPUT_FILE = 2                  /* another file the command reads by its name: a transform or split tool
                                            definition given as a file (the command line form below) */
} cadn_op_input_role;

/* Parameter keys. Each key holds one kind of value (ints, reals or text); setting a key again replaces it. The
   values are what the command takes as its arguments, in that order - the request is turned into the argument list
   of the command (integers as decimal text, reals as the shortest text that parses back to the same double), so a
   request takes the paths the command takes, its checks and messages included. */
typedef enum cadn_op_key
{
    /* ints: the ids after the file names - face ids (REVERSE_FACES, DEFEATURE, ids one based), solid ids
       (MERGE_SOLIDS, REMOVE_SOLIDS) */
    CADN_KEY_IDS = 1,
    /* ints: the face groups as the commands take them: the number of groups, then per group the solid number, the
       number of face ids and the ids (OFFSET_FACES after the offset, DEFEATURE_COMPOUND, REMOVE_FACES,
       REMOVE_COMPOUND_FACES, FUSE_FACES) */
    CADN_KEY_FACE_GROUPS = 2,
    CADN_KEY_OFFSET = 3,                 /* reals, 1: OFFSET_FACES */
    CADN_KEY_REPAIR_OPTIONS = 4,         /* ints, 1: REPAIR, REPAIR_PREVIEW (the sum of the repair flags) */
    CADN_KEY_TOLERANCE = 5,              /* reals, 1: REPAIR, REPAIR_PREVIEW */
    CADN_KEY_NUM_OF_SPLIT_FACES = 6,     /* ints, 1: SPLIT_CLOSED_FACES, REPAIR_PREVIEW (the last argument); absent: none */
    /* The transform (TRANSFORM), as cadn_op_request_set_transform sets it: ints {type, number of copies} with
       type -1 for a definition without a type; reals {point[3], direction[3], angle in degrees, factors[3]} */
    CADN_KEY_TRANSFORM_INTS = 7,
    CADN_KEY_TRANSFORM_REALS = 8,
    CADN_KEY_TRANSFORM_DEFINITION = 9,   /* text: a transform definition file instead of the two keys above */
    CADN_KEY_TWO_POINTS_FACE = 10,       /* ints, 1: SPLIT_FACE_TWO_POINTS, the face id (one based) */
    CADN_KEY_TWO_POINTS = 11,            /* reals, 6: x1 y1 z1 x2 y2 z2 */
    /* The split tool (SPLIT, SPLIT_PREVIEW): either the text of a tool definition file, its "Source file" lines
       naming the CADN_INPUT_TOOL_SOURCE inputs in order, or the fields below (those of pmxcad::SplitToolDefinition;
       a key not set keeps the default of the field) */
    CADN_KEY_SPLIT_TOOL_DEFINITION = 20, /* text */
    CADN_KEY_TOOL_TYPE = 21,             /* text: Plane, ExtendFace, ExtrudeEdges, TwoPointLine */
    CADN_KEY_SPLIT_TARGET = 22,          /* text: Shell, or nothing */
    CADN_KEY_FUZZY_VALUE = 23,           /* reals, 1 */
    CADN_KEY_TOOL_OFFSET = 24,           /* reals, 1 */
    CADN_KEY_EXTENT = 25,                /* reals, 6 */
    CADN_KEY_PLANE_ORIGIN = 26,          /* reals, 3 */
    CADN_KEY_PLANE_NORMAL = 27,          /* reals, 3 */
    CADN_KEY_POINT_1 = 28,               /* reals, 3 */
    CADN_KEY_POINT_2 = 29,               /* reals, 3 */
    CADN_KEY_EXTRUSION_OFFSET = 30,      /* reals, 3 */
    CADN_KEY_EXTRUSION_VECTOR = 31,      /* reals, 3 */
    CADN_KEY_SOLID_IDS = 32,             /* ints */
    /* ints: the face ids of the tool in groups {source, count, ids...}, source -1 for the shape being split, else
       the index of the source among the CADN_INPUT_TOOL_SOURCE inputs; ids before any source come first */
    CADN_KEY_TOOL_FACE_GROUPS = 33,
    CADN_KEY_TOOL_EDGE_GROUPS = 34,      /* ints: the edge ids of the tool, grouped as the face ids */
    CADN_KEY_TARGET_FACE_GROUPS = 35,    /* ints: {target solid, count, ids...} per group */
    /* Names, for the text the commands print and nothing else */
    CADN_KEY_OUTPUT_NAME = 50,           /* text: the output file the command is given; default the name of input 0 */
    CADN_KEY_DIVIDED_NAME = 51,          /* text: the file SplitClosedFacesOfBrep writes; default "divided.brep" */
    CADN_KEY_TARGET_FILE = 52,           /* text: the STEP file STEP_ASSEMBLY and SAVE_STEP write (a real path) */
    /* text: the command line form, used by the legacy commands of NetGenMesher.exe. The arguments after the
       command, each ended by a zero byte, exactly as the exe was given them; they replace every other key. Inputs
       are found by the names the arguments give (a missing one is a missing file, as on disk), the files the
       command writes come back as the result's files (cadn_op_result_get_file) and nothing is written to disk but
       a STEP file. The result has outputs and side data as with typed keys */
    CADN_KEY_COMMAND_LINE = 60,
    /* ints, 1: 1 hands every piece of the text the operation prints to the log callback as well, the moment it is
       printed, on the calling thread (no lock of the library held); the result keeps it all the same. Used by the
       commands of NetGenMesher.exe, which print it to stdout and stderr as the old exe did */
    CADN_KEY_STREAM_LOG = 61
} cadn_op_key;

/* What PrePoMax does with an output once the command and the division after it are done */
typedef enum cadn_op_import_form
{
    CADN_IMPORT_NONE = 0,                /* nothing: the text alone (RemoveCompoundGeometrySolids) */
    CADN_IMPORT_PART = 1,                /* ImportBrepPartFile: one part, BREP_VISUALIZATION of the text (F1, F2) */
    CADN_IMPORT_COMPOUND = 2,            /* ImportBrepCompoundPart: divided again, split to parts, a vis per part (F3) */
    CADN_IMPORT_AUTO = 3,                /* ReplaceSplitGeometryPart: PART when the vis counts at most one solid or
                                            fails, else COMPOUND (F4) */
    CADN_IMPORT_PARTS_OF_ASSEMBLY = 4,   /* SplitAssembly(BREP_ASSEMBLY_SPLIT_TO_PARTS, 1) and a vis per part (offset) */
    CADN_IMPORT_KEPT_SOLIDS = 5          /* REMOVE_COMPOUND_FACES as DeleteCompoundPartFaces decides: the kept solids
                                            are the solids of the input shape less the opened (CADN_OP_ARRAY_OPENED)
                                            and the removed ones (CADN_OP_ARRAY_REMOVED); more than one: AUTO when
                                            count_bodies is set (a compound with cell sub parts, F4: PART when the
                                            vis counts one solid or fails), else COMPOUND (F6); one: PART (F7);
                                            none: NONE. For another operation or output: by the solids of the text */
} cadn_op_import_form;

/* The follow-up block */
#define CADN_OP_WANT_HISTORY 2
typedef struct cadn_op_follow_up
{
    int32_t struct_size;
    int32_t num_of_split_faces;          /* Controller.NumOfAutomaticSplitFaces when the operation is called */
    int32_t divide_after;                /* 1: SplitClosedFacesOfBrep(result, num_of_split_faces) on every result
                                            output (not on pieces and opened solids), as Defeature, Fuse Faces and
                                            Repair do */
    int32_t import_form;                 /* cadn_op_import_form of the results and pattern copies */
    int32_t secondary_import_form;       /* cadn_op_import_form of the pieces and the opened solids */
    int32_t count_bodies;                /* 1: the solid and shell counts of the vis of every output's text, before its
                                            import, as TryGetSplitGeometryBodyCounts counts them (F4, F5) */
    int32_t count_input_bodies;          /* 1: the same counts of input 0 (TryGetSplitGeometryPartBodyCounts, F5) */
    int32_t want_history;                /* CADN_OP_WANT_HISTORY (2): the history of the operation
                                            (cadn_op_result_get_history); 0 or 1: none (count 0). The history costs a
                                            reading of every input and output text and a geometric comparison, about
                                            as long as the operation on large shapes, so it is made only when asked.
                                            The field was no_history (0 history, 1 none) in the first version: a
                                            request of that version gets no history either way */
    cadn_vis_parameters vis;             /* the visualization of every import */
} cadn_op_follow_up;

/* Kinds of an output */
typedef enum cadn_op_output_role
{
    CADN_OUTPUT_RESULT = 0,              /* the output file of the command */
    CADN_OUTPUT_PATTERN_COPY = 1,        /* copy k of a transform: <out>_000k.brep, index k */
    CADN_OUTPUT_PIECE = 2,               /* REMOVE_FACES: piece k beside the output, <out>_000k.brep */
    CADN_OUTPUT_OPENED_SOLID = 3         /* REMOVE_COMPOUND_FACES: file k of an opened solid, source_solid its solid */
} cadn_op_output_role;

/* Side data, the files the commands write beside their output, as numbers */
typedef enum cadn_op_array
{
    CADN_OP_ARRAY_SPLIT_ORIGINS = 0,             /* BREP_SPLIT <out>.origins: one solid number per output solid */
    CADN_OP_ARRAY_COMPOUND_ORIGIN_OFFSETS = 1,   /* BREP_COMPOUND <out>.origins: as CADN_ARRAY_SOLID_ORIGIN_OFFSETS */
    CADN_OP_ARRAY_COMPOUND_ORIGINS = 2,          /* ... and CADN_ARRAY_SOLID_ORIGINS (a line of 0 is one value 0) */
    CADN_OP_ARRAY_REMOVED_REPEATED_SOLIDS = 3,   /* BREP_COMPOUND: one value, the solids listed twice and removed */
    CADN_OP_ARRAY_PIECES = 4,                    /* REMOVE_FACES <out>.pieces: one value */
    CADN_OP_ARRAY_OPENED = 5,                    /* REMOVE_COMPOUND_FACES <out>.opened: pairs {solid, number of files} */
    CADN_OP_ARRAY_REMOVED = 6,                   /* REMOVE_COMPOUND_FACES <out>.removed: solid numbers */
    CADN_OP_ARRAY_INPUT_BODY_COUNTS = 7          /* count_input_bodies: {solids, shells}, -1 -1 when the vis failed */
} cadn_op_array;

/* Request */
CADN_API cadn_status CADN_CALL cadn_op_request_create(int32_t operation, cadn_op_request* request);
CADN_API cadn_status CADN_CALL cadn_op_request_release(cadn_op_request request);
/* Adds an input: its role, a key of the caller (a part id; not used by the library), the name of the file the command
   would read it from (for the messages; null or "" gives "geometry.brep"), the brep text as PrePoMax stores it
   (CADFileData, LF or CRLF) and a companion text (the .colors file; null for none, the default of operations) */
CADN_API cadn_status CADN_CALL cadn_op_request_add_input(cadn_op_request request, int32_t role, int32_t key,
                                                         const char* name, const char* brep_text, int64_t brep_length,
                                                         const char* companion_text, int64_t companion_length);
CADN_API cadn_status CADN_CALL cadn_op_request_set_ints(cadn_op_request request, int32_t key, const int32_t* values,
                                                        int64_t count);
CADN_API cadn_status CADN_CALL cadn_op_request_set_reals(cadn_op_request request, int32_t key, const double* values,
                                                         int64_t count);
CADN_API cadn_status CADN_CALL cadn_op_request_set_text(cadn_op_request request, int32_t key, const char* text,
                                                        int64_t length);
/* CADN_KEY_TRANSFORM_INTS and _REALS from the struct of cad_native.h */
CADN_API cadn_status CADN_CALL cadn_op_request_set_transform(cadn_op_request request, const cadn_transform* transform);
CADN_API cadn_status CADN_CALL cadn_op_request_set_follow_up(cadn_op_request request, const cadn_op_follow_up* follow_up);
/* "PMXCADRQ" (cad_operation_format.txt), checked on read as a package is: magic, version, length, CRC, counts */
CADN_API cadn_status CADN_CALL cadn_op_request_write(cadn_op_request request, const char* file_name);
CADN_API cadn_status CADN_CALL cadn_op_request_read(const char* file_name, cadn_op_request* request);

/* Runs the operation and its follow-ups in this process. CADN_OK when a result was made - also when the operation
   failed, which the result says (its status and error); a status other than CADN_OK for a request that cannot be
   run (no input, a bad follow-up block), for CADN_ERROR_CANCELLED, and CADN_ERROR_ACCESS_VIOLATION when a fatal
   fault happened during the call (the fault counter of cad_native.h moved, whether or not a catch of the command,
   PrePoMaxCad or OpenCASCADE swallowed it): no result then, and the process is damaged, as the legacy exe would
   have crashed. By the rule of gate B this is for operations that neither triangulate, check, heal nor
   run a boolean (exports, remove solids, previews without booleans, a request without follow-ups); the worker is the
   default for the rest. progress is called with the stage of the follow-ups; a non-zero return cancels (no result,
   CADN_ERROR_CANCELLED). The log text goes into the result and not to the log callback (CADN_KEY_STREAM_LOG sends
   it to the callback as well); a call that gives no result (a fault, a cancel) hands the text printed until then
   to the callback before it returns, so what ran last can be seen. */
CADN_API cadn_status CADN_CALL cadn_op_run(cadn_op_request request, cadn_progress_callback progress, void* user_data,
                                           cadn_op_result* result);

/* Result */
typedef struct cadn_op_result_info
{
    int32_t operation;                   /* cadn_operation */
    int32_t status;                      /* CADN_OK; CADN_ERROR_OPERATION_FAILED (the command ended with exit code 1,
                                            or a follow-up failed); CADN_ERROR_INVALID_ARGUMENT or CADN_ERROR_FILE (an
                                            argument or a file the library checks on its own, as a parameter of the
                                            wrong type or a STEP target without a name); CADN_ERROR_OCCT (a
                                            Standard_Failure); CADN_ERROR_INTERNAL (another exception). Never
                                            CADN_ERROR_ACCESS_VIOLATION: a fault gives no result */
    int32_t exit_code;                   /* the exit code the command would have ended with: 0 or 1 */
    int32_t num_of_outputs;
    int32_t num_of_log_entries;
    int32_t has_preview;
    int32_t num_of_files;                /* the files the command wrote (CADN_KEY_COMMAND_LINE only), else 0 */
    const char* error;                   /* null when status is CADN_OK; else the error lines the command printed,
                                            else its last line */
} cadn_op_result_info;
CADN_API cadn_status CADN_CALL cadn_op_result_get_info(cadn_op_result result, cadn_op_result_info* info);
/* The text in the order it was printed, one entry per flushed piece (a line with its "\n" as a rule): level
   CADN_LOG_TEXT for what the commands print to stdout, CADN_LOG_ERROR for stderr */
/* File index of the files the command wrote (CADN_KEY_COMMAND_LINE), in the order of their first write, those
   still there at the end: the name as the command was given it, the bytes, and text_mode 1 for a file the exe
   writes in text mode (LF written as CRLF; the side files and previews) or 0 for its bytes as they are (brep) */
CADN_API cadn_status CADN_CALL cadn_op_result_get_file(cadn_op_result result, int32_t index, const char** name,
                                                       const char** bytes, int64_t* length, int32_t* text_mode);
CADN_API cadn_status CADN_CALL cadn_op_result_get_log_entry(cadn_op_result result, int32_t index, int32_t* level,
                                                            const char** text, int64_t* length);
typedef struct cadn_op_output_info
{
    int32_t role;                        /* cadn_op_output_role */
    int32_t index;                       /* copy, piece or file number k (from 1); 0 for the result */
    int32_t source_solid;                /* the opened solid of a CADN_OUTPUT_OPENED_SOLID, else 0 */
    int32_t divided;                     /* -1 not asked (no divide_after or num_of_split_faces <= 1), 0 the division
                                            failed and the text is the command's output, 1 divided (the text is
                                            written again even when nothing was divided) */
    int32_t import_form;                 /* the form taken: AUTO and KEPT_SOLIDS resolved to PART, COMPOUND or NONE */
    int32_t num_of_solids;               /* the counts of count_bodies; -1 when the vis failed or was not asked */
    int32_t num_of_shells;
    int32_t reserved;
    const char* brep_text;               /* the stored text at the end of the chain: after divide_after, and for a
                                            COMPOUND the compound's text after its own division (part 0) */
    int64_t brep_text_length;
    cadn_assembly parts;                 /* the imported parts, null for NONE. Owned by the result: never released by
                                            the caller. PART: one part, kind SOLID or SHELL, legacy name "part".
                                            COMPOUND and PARTS_OF_ASSEMBLY: part 0 the compound, its sub parts after
                                            it, as cadn_assembly_import_compound_text gives them */
} cadn_op_output_info;
CADN_API cadn_status CADN_CALL cadn_op_result_get_output(cadn_op_result result, int32_t index, cadn_op_output_info* output);
/* Side data, library owned; an array the operation did not give: count 0, values null */
CADN_API cadn_status CADN_CALL cadn_op_result_get_array(cadn_op_result result, int32_t array, const int32_t** values,
                                                        int64_t* count);
/* The preview of SPLIT_PREVIEW and REPAIR_PREVIEW: polylines (the "Edge: n" blocks) and points (the "Point:" lines
   of a repair preview), every coordinate the double the 15 digit text of the preview file parses back to */
typedef struct cadn_op_preview
{
    int32_t num_of_polylines;    const int32_t* polyline_lengths;   /* points per polyline */
    int64_t num_of_points;       const double* points;              /* 3 per point, the polylines one after another */
    int32_t num_of_vertices;     const double* vertices;            /* 3 per point */
} cadn_op_preview;
CADN_API cadn_status CADN_CALL cadn_op_result_get_preview(cadn_op_result result, cadn_op_preview* preview);

/* History (decision 8). Per input of the operation and per entity kind: for every entity id of the input (ids in
   the BuildEntityMaps order of the input as read from its text) the ids it became in an output (ids in the order of
   that output's FINAL text read back) and its state; and the output entities no input entity became.
   state: 0 kept (one new id, the same entity), 1 modified (new ids, possibly several), 2 deleted (no new id),
   3 unknown (not traced: an entity without samples has no new ids; one that cannot be told apart from another
   old entity it lies on has the new ids it may have become). completeness: 0 none (the table is empty), 1 partial
   (an entity is unknown, or an offset: its patches lie off the faces they came from and come out generated),
   2 complete.
   How: every step goes through text, so entities are matched by geometry over the whole chain - one lies on the
   other (a point inside a face's boundary on the other face, same surface, normal pointing the same way; a point
   of an edge on the other edge; a point inside a solid in the other solid). The solids are matched first; the
   faces and edges of solids that all have a match are matched only against the faces and edges of the solids
   those became, so coincident faces and edges of two touching solids are not mixed. Kept = the only match both
   ways with the same type, size, centre, box and orientation (a solid only when all its faces are kept); a face
   turned inside out is modified to its look-alike; a transform maps by index, every entity modified (moved),
   composed with the geometric history of its follow-ups. A table is per output: in a table "deleted" means "not
   in this output" (a piece or a pattern copy is another output).
   What complete guarantees: every old entity got a state by these rules and none of them was found ambiguous. It
   does not prove the geometry: "kept" is decided by type, area, centre, box and the normal at the samples, so a
   face changed inside its boundary in a way that keeps all of them (inner loops moved symmetrically) is reported
   kept. The ids are not checked against the output's entity counts when a result is read: a reader indexes with
   them only after checking them. */
typedef enum cadn_history_state { CADN_HISTORY_KEPT = 0, CADN_HISTORY_MODIFIED = 1, CADN_HISTORY_DELETED = 2,
                                  CADN_HISTORY_UNKNOWN = 3 } cadn_history_state;
typedef struct cadn_op_history
{
    int32_t input;                       /* index of the input */
    int32_t output;                      /* index of the output the new ids are counted in */
    int32_t kind;                        /* CADN_SOLID, CADN_FACE or CADN_EDGE */
    int32_t completeness;
    int32_t num_of_old_ids;
    const int32_t* offsets;              /* num_of_old_ids + 1: the new ids of old id i are new_ids[offsets[i-1]..offsets[i]) */
    const int32_t* new_ids;
    const int32_t* states;               /* per old id */
    int32_t num_of_generated;
    const int32_t* generated_ids;        /* output ids no input entity of this kind became (new faces of a split...) */
} cadn_op_history;
CADN_API cadn_status CADN_CALL cadn_op_result_get_history_count(cadn_op_result result, int32_t* count);
CADN_API cadn_status CADN_CALL cadn_op_result_get_history(cadn_op_result result, int32_t index, cadn_op_history* history);
/* "PMXCADOP" (cad_operation_format.txt); read checks magic, version, length, CRC and every count and range before
   anything is allocated or exposed, and the parts with cadn_assembly_read_package's checks (a part's block is
   checked when it is loaded: cadn_assembly_get_part can give CADN_ERROR_FILE). write writes <name>.tmp and moves
   it over <name>, so a failure never leaves a broken result under the name */
CADN_API cadn_status CADN_CALL cadn_op_result_write(cadn_op_result result, const char* file_name);
CADN_API cadn_status CADN_CALL cadn_op_result_read(const char* file_name, cadn_op_result* result);
CADN_API cadn_status CADN_CALL cadn_op_result_release(cadn_op_result result);

#ifdef __cplusplus
}
#endif
#endif
