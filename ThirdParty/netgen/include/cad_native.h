/* PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
 *
 * cadNative: the flat C API between PrePoMax and PrePoMaxCad (OpenCASCADE 8.0.1).
 *
 * Conventions (those of vtkNativeCore.h, with the differences named)
 * - Every function but cadn_get_api_version returns a cadn_status. CADN_OK is 0; anything else is an error whose
 *   message is read with cadn_get_last_error on the same thread. The last error is per thread and is the message of
 *   the last call on that thread that failed; a call that succeeds leaves it as it was. No C++ exception crosses the
 *   API: every function catches Standard_Failure, std::exception and everything else.
 * - Signals: every call installs OpenCASCADE's structured exception translator on the calling thread for the time of
 *   the call (OSD::SetThreadLocalSignal, floating point traps off) and restores the translator and the floating point
 *   control word of the thread when it returns, so an access violation becomes an exception instead of ending the
 *   process. Not contained: a truncated or NaN filled brep text can hang OpenCASCADE (gate B of
 *   Dev/Plans/Geometry/Kernel_Log.md); text that may be damaged is read in the worker process.
 * - Fatal faults: a vectored exception handler counts every structured exception the legacy exe died of - access
 *   violation, in-page error, illegal or privileged instruction, stack overflow, integer divide by zero, integer
 *   overflow, array bounds, misalignment, a non-continuable exception or an invalid disposition - whose address lies
 *   in a TK*.dll, cadNative.dll, nglib.dll, pthreadVC2.dll, zlib.dll or NetGenMesher.exe, or in the C runtime (and
 *   OpenMP) while a call of the library runs - on any thread, the threads of OpenCASCADE's pool included, and
 *   whoever caught it afterwards (OpenCASCADE, PrePoMaxCad or the library itself). The modules are taken at the first
 *   call and every one loaded later is added by the loader's notification. A call during which the count moved
 *   returns CADN_ERROR_ACCESS_VIOLATION whatever it would have returned: the handles it gave out are released and
 *   its output variables set to null, the files it wrote are deleted, and an import keeps no assembly and no
 *   package; the process must be treated as damaged. A fault of a call on another thread at the same time fails
 *   this call too. When the list of the modules cannot be taken the counter is not installed and every call fails
 *   with CADN_ERROR_INTERNAL until it is. A stack overflow is counted like the others when the thread survives it
 *   (the call fails and the thread gets its guard page back); one on a thread without a guard of the library, or a
 *   second one before the guard page is back, ends the process. cadn_get_fault_count reads the count.
 * - Process wide state the library changes: the vectored exception handler and a loader notification (installed
 *   at the first call, removed when the library is unloaded with FreeLibrary), the printers of the default messenger
 *   of its OpenCASCADE (replaced at the first call, see cadn_set_log_callback), the log sink of PrePoMaxCad (set when
 *   the library is loaded), and the size of the default thread pool, only through cadn_init. The translator and the
 *   floating point control word are per thread and restored.
 * - Objects are opaque handles: a shape (cadn_shape), the result of an operation (cadn_result), and later a
 *   visualization (cadn_vis) and an assembly import (cadn_assembly). A handle is a number registered in the library,
 *   not a pointer: a released, never created or foreign handle, or one of another kind, gives
 *   CADN_ERROR_INVALID_HANDLE and never a crash. Handle numbers are not reused.
 * - Threads: an object is used by one thread at a time; different objects may be used on different threads at once.
 *   A call that takes two shapes uses both. A release while another thread uses the object is safe: the object lives
 *   until that call ends. The data exchange of OpenCASCADE (STEP and IGES reading, STEP writing) runs under one lock
 *   of the library, since its parameters and XCAF application are global: such calls on several threads wait for
 *   each other.
 * - Ids are 1-based and counted in the order of OCCGeometry::BuildFMap (pmxcad::BuildEntityMaps), the ids PrePoMax
 *   uses: the solids, each followed by its shells, faces, wires, edges and vertices, then the free shells, faces,
 *   wires, edges and vertices.
 * - Arrays in are a pointer and an element count, owned by the caller and only read during the call.
 * - Strings in are UTF-8 and zero terminated, file names included; files are opened through their wide (UTF-16)
 *   path, so a name outside the ANSI code page works.
 * - Strings out: small ones (the last error, the version) are written into a caller buffer with the two-call pattern
 *   of vtkNative - a null or too small buffer gives CADN_ERROR_BUFFER_TOO_SMALL with *required set, and required
 *   counts the terminating zero. Large ones (brep text) are library owned: a pointer and a byte length, valid until
 *   the object that owns them is released or the same call is made again on it.
 * - Sizes and counts of bulk data are int64; ids and counts of entities are int32; coordinates are double, in the
 *   length unit of the model; angles are in radians unless the comment says otherwise.
 * - Every options structure starts with struct_size, which the caller sets to sizeof(the structure).
 */
#ifndef CAD_NATIVE_H
#define CAD_NATIVE_H

#include <stdint.h>

#if defined(_WIN32)
#  if defined(CADNATIVE_EXPORTS)
#    define CADN_API __declspec(dllexport)
#  else
#    define CADN_API __declspec(dllimport)
#  endif
#  define CADN_CALL __cdecl
#else
#  define CADN_API
#  define CADN_CALL
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* Raised whenever the C API changes incompatibly; the managed side refuses a library with another value */
#define CADN_API_VERSION 2

typedef enum cadn_status
{
    CADN_OK = 0,
    CADN_ERROR_INVALID_ARGUMENT = 1,
    CADN_ERROR_INVALID_HANDLE = 2,
    CADN_ERROR_BUFFER_TOO_SMALL = 3,
    CADN_ERROR_NOT_FOUND = 4,          /* an id no entity has, or a result shape already taken */
    CADN_ERROR_OCCT = 5,               /* a Standard_Failure; the message holds its type name and text */
    CADN_ERROR_INTERNAL = 6,           /* a std::exception or an exception of no known type */
    CADN_ERROR_CANCELLED = 7,
    CADN_ERROR_FILE = 8,               /* a file that cannot be opened, read or written */
    CADN_ERROR_ACCESS_VIOLATION = 9,   /* OSD_Exception_ACCESS_VIOLATION, an access violation translated */
    CADN_ERROR_NOT_IMPLEMENTED = 10,   /* declared, not in this build */
    CADN_ERROR_OPERATION_FAILED = 11   /* the geometry operation ran and could not give a result */
} cadn_status;

typedef enum cadn_log_level { CADN_LOG_TEXT = 0, CADN_LOG_WARNING = 1, CADN_LOG_ERROR = 2 } cadn_log_level;
typedef enum cadn_stage { CADN_STAGE_READ = 0, CADN_STAGE_TRANSFER = 1, CADN_STAGE_PARTS = 2, CADN_STAGE_FUSE = 3,
                          CADN_STAGE_TRIANGULATE = 4, CADN_STAGE_METADATA = 5 } cadn_stage;
typedef enum cadn_entity_kind
{
    CADN_SOLID = 0, CADN_SHELL = 1, CADN_FACE = 2, CADN_EDGE = 3, CADN_VERTEX = 4, CADN_WIRE = 5
} cadn_entity_kind;

typedef struct cadn_shape_s* cadn_shape;
typedef struct cadn_result_s* cadn_result;
typedef struct cadn_vis_s* cadn_vis;
typedef struct cadn_assembly_s* cadn_assembly;

/* The text of the CAD code, one call per flushed piece; it usually ends with a new line. Called on the thread that
   made the call into the library, during that call, with no lock of the library held: calls on several threads may
   call it at the same time, so it must be thread safe. The text of an import comes part after part in order. The
   message is valid only during the call. The callback should not call the library; it may wait for other threads,
   since nothing of the library is locked while it runs: the text printed under the lock of the data exchange (the
   STEP and IGES readers, the STEP writer) is kept and handed to the callback after the lock is released. Text
   OpenCASCADE sends from its pool threads through the default messenger (none is known today) would come on such a
   thread. */
typedef void (CADN_CALL* cadn_log_callback)(void* user_data, int32_t level, const char* message);
/* Called on the thread that made the call into the library; total 0 when unknown. A non-zero return cancels: the
   call ends with CADN_ERROR_CANCELLED */
typedef int32_t (CADN_CALL* cadn_progress_callback)(void* user_data, int32_t stage, int64_t done, int64_t total);

/* ---------------------------------------------------------------------------------------------------------------
   Library
   --------------------------------------------------------------------------------------------------------------- */
typedef struct cadn_init_options
{
    int32_t struct_size;
    int32_t num_of_threads;   /* threads of OSD_ThreadPool::DefaultPool, the pool OpenCASCADE runs its parallel
                                 algorithms on; 0 = the number of logical processors */
    int32_t reserved;         /* 0. Was translate_signals: signals are never set process wide (see the top) */
} cadn_init_options;

CADN_API int32_t     CADN_CALL cadn_get_api_version(void);
/* The OpenCASCADE version the library was built with, "8.0.1" */
CADN_API cadn_status CADN_CALL cadn_get_occt_version(char* buffer, int32_t capacity, int32_t* required);
/* Sets the size of the default thread pool of OpenCASCADE. Call it before other calls of the library, or when no
   other call runs: resizing a pool another thread uses fails (CADN_ERROR_OCCT). Never called: OpenCASCADE creates
   the pool at its first use with the number of logical processors, and every function works as well. No other
   function of the library resizes the pool. */
CADN_API cadn_status CADN_CALL cadn_init(const cadn_init_options* options);
CADN_API cadn_status CADN_CALL cadn_get_last_error(char* buffer, int32_t capacity, int32_t* required);
/* The number of fatal faults counted in the process so far (see Fatal faults at the top) */
CADN_API cadn_status CADN_CALL cadn_get_fault_count(int64_t* count);
/* Routes the text of the CAD code to the callback; null drops it. Until a callback is set the text is dropped: the
   library never writes to stdout or stderr of the process that loads it. The messages OpenCASCADE itself sends
   through Message::DefaultMessenger (the statistics of the STEP writer, a brep of another version) come through the
   callback too: the library replaces the printers of the default messenger of its OpenCASCADE at its first call.
   Process wide, one callback at a time. */
CADN_API cadn_status CADN_CALL cadn_set_log_callback(cadn_log_callback callback, void* user_data);

/* ---------------------------------------------------------------------------------------------------------------
   Shapes
   A shape is immutable: an operation makes a new shape and never changes the ones it is given. A shape keeps the
   text it was made from (its source text): every operation starts from a fresh read of that text, exactly as
   NetGenMesher.exe starts from reading its input file.
   --------------------------------------------------------------------------------------------------------------- */
/* Reads the text of a .brep file. Line ends LF or CRLF: CRLF is read as LF, as reading the file in text mode does,
   so the shape equals the one BRepTools::Read gives for the file holding the text. Text that holds no shape gives
   CADN_ERROR_INVALID_ARGUMENT. */
CADN_API cadn_status CADN_CALL cadn_shape_read_brep_text(const char* text, int64_t length, cadn_shape* shape);
/* Reads a .brep file. With read_companion 1 the companion file <stem>.colors beside it (the name without its last
   extension, plus ".colors") is read too when it exists; its lines become the companion properties of the shape. */
CADN_API cadn_status CADN_CALL cadn_shape_read_brep_file(const char* file_name, int32_t read_companion, cadn_shape* shape);
/* Replaces the companion properties with those of the text of a .colors file (null or length 0 clears them). They
   are appended to the entities of the vis metadata. */
CADN_API cadn_status CADN_CALL cadn_shape_set_companion_text(cadn_shape shape, const char* text, int64_t length);
/* The brep text NetGenMesher.exe writes for this shape, byte for byte its file (LF line ends): for a shape read
   from text or a file, pmxcad::WriteBrepString of the shape read; for a shape an operation made, the text the exe
   writes into the output file of that operation. Never holds triangles that the library added. Library owned:
   *text is valid until the shape is released; a second call returns the same buffer. *text is zero terminated,
   *length does not count the zero. */
CADN_API cadn_status CADN_CALL cadn_shape_write_brep_text(cadn_shape shape, const char** text, int64_t* length);
CADN_API cadn_status CADN_CALL cadn_shape_release(cadn_shape shape);
typedef struct cadn_entity_counts { int32_t solids, shells, faces, wires, edges, vertices; } cadn_entity_counts;
/* Counted by the BuildFMap order, the ids PrePoMax uses */
CADN_API cadn_status CADN_CALL cadn_shape_get_entity_counts(cadn_shape shape, cadn_entity_counts* counts);

/* ---------------------------------------------------------------------------------------------------------------
   Queries. An id that no entity of its kind has gives CADN_ERROR_NOT_FOUND. A face is taken with the orientation it
   has in the face map (the orientation the vis metadata reports): its normal points out of the material of a solid.
   The batch functions take count points and fill count entries of every output array that is not null.
   --------------------------------------------------------------------------------------------------------------- */
/* GeomAbs_SurfaceType, the classification of the "type" property of the vis metadata (BRepAdaptor_Surface) */
typedef enum cadn_surface_type
{
    CADN_SURFACE_PLANE = 0, CADN_SURFACE_CYLINDER = 1, CADN_SURFACE_CONE = 2, CADN_SURFACE_SPHERE = 3,
    CADN_SURFACE_TORUS = 4, CADN_SURFACE_BEZIER = 5, CADN_SURFACE_BSPLINE = 6, CADN_SURFACE_REVOLUTION = 7,
    CADN_SURFACE_EXTRUSION = 8, CADN_SURFACE_OFFSET = 9, CADN_SURFACE_OTHER = 10
} cadn_surface_type;
/* GeomAbs_CurveType, the "type" property of an edge in the vis metadata (BRepAdaptor_Curve) */
typedef enum cadn_curve_type
{
    CADN_CURVE_LINE = 0, CADN_CURVE_CIRCLE = 1, CADN_CURVE_ELLIPSE = 2, CADN_CURVE_HYPERBOLA = 3,
    CADN_CURVE_PARABOLA = 4, CADN_CURVE_BEZIER = 5, CADN_CURVE_BSPLINE = 6, CADN_CURVE_OFFSET = 7,
    CADN_CURVE_OTHER = 8
} cadn_curve_type;
/* A face's surface. The parameters are those of the vis metadata, located (the face's location applied):
   plane: location = origin of its position, axis = the normal of the surface (not reversed for a Reversed face),
          x_direction;
   cylinder: location and axis of the axis, x_direction, radius;
   cone: location and axis, x_direction, radius = reference radius, semi_angle;
   sphere: location = center, axis, x_direction, radius;
   torus: location = center, axis, x_direction, radius = major radius, minor_radius;
   surface of revolution: location and axis of the axis of revolution;
   surface of extrusion: axis = extrusion direction.
   Fields a type does not use are 0. u_min..v_max are BRepTools::UVBounds of the face, the box of the parameters of
   its boundary; a period is 0 when the surface is not periodic in that direction. */
typedef struct cadn_surface_info
{
    int32_t type;            /* cadn_surface_type */
    int32_t reversed;        /* 1 when the face is TopAbs_REVERSED in the face map: its normal is minus du x dv */
    int32_t u_periodic;
    int32_t v_periodic;
    double u_min, u_max, v_min, v_max;
    double u_period, v_period;
    double location[3];
    double axis[3];
    double x_direction[3];
    double radius;
    double minor_radius;
    double semi_angle;
} cadn_surface_info;
/* An edge's curve, located. t_min and t_max are BRep_Tool::Range of the edge (FirstParameter and LastParameter of
   BRepAdaptor_Curve), the parameter t of the edge functions.
   line: location = the point at t = 0, direction;
   circle: location = center, direction = axis, x_direction, radius;
   ellipse, hyperbola: location = center, direction = axis, x_direction, radius = major, minor_radius = minor;
   parabola: location = vertex, direction = axis, x_direction, radius = focal length.
   A degenerated edge (the pole of a sphere) has no curve: type CADN_CURVE_OTHER, degenerated 1, the range of its
   pcurve. */
typedef struct cadn_curve_info
{
    int32_t type;            /* cadn_curve_type */
    int32_t reversed;        /* 1 when the edge is TopAbs_REVERSED in the edge map */
    int32_t periodic;
    int32_t closed;          /* BRepAdaptor_Curve::IsClosed, as the "closed" property of a circle */
    int32_t degenerated;
    int32_t reserved;
    double t_min, t_max;
    double period;           /* 0 when not periodic */
    double location[3];
    double direction[3];
    double x_direction[3];
    double radius;
    double minor_radius;
} cadn_curve_info;
CADN_API cadn_status CADN_CALL cadn_face_get_surface(cadn_shape shape, int32_t face_id, cadn_surface_info* info);
CADN_API cadn_status CADN_CALL cadn_edge_get_curve(cadn_shape shape, int32_t edge_id, cadn_curve_info* info);

/* Points of a face at count parameter pairs uv (2 per point). points: 3 per point. normals: 3 per point, the unit
   normal of the face (reversed for a Reversed face), 0 0 0 where it is not defined (a pole). normal_defined: 1 or 0
   per point. A parameter pair outside the face is evaluated on its surface. */
CADN_API cadn_status CADN_CALL cadn_face_evaluate(cadn_shape shape, int32_t face_id, int32_t count, const double* uv,
                                                  double* points, double* normals, int32_t* normal_defined);
/* Points of an edge at count parameters t. tangents: 3 per point, the unit tangent in the direction of increasing t
   (not reversed for a Reversed edge), 0 0 0 where it is not defined. A degenerated edge gives its vertex. */
CADN_API cadn_status CADN_CALL cadn_edge_evaluate(cadn_shape shape, int32_t edge_id, int32_t count, const double* t,
                                                  double* points, double* tangents);
/* Principal curvatures of a face at count parameter pairs uv (BRepLProp_SLProps). curvatures: 2 per point, the
   maximum then the minimum curvature, signed with respect to the normal of the face: positive where the face bends
   toward its normal (the inside of a hole in a solid is positive, a convex cylinder negative). directions: 6 per
   point, the unit directions of the two. defined: 1 or 0 per point; 0 leaves curvatures and directions 0. */
CADN_API cadn_status CADN_CALL cadn_face_get_curvatures(cadn_shape shape, int32_t face_id, int32_t count, const double* uv,
                                                        double* curvatures, double* directions, int32_t* defined);

/* The point of the face nearest to each of count points (3 per point), the face as bounded by its edges.
   closest: 3 per point; uv: 2 per point, the parameters of the closest point on the surface (on a boundary edge
   from its pcurve); distances: 1 per point; on_boundary: 1 when the closest point lies on an edge or a vertex of
   the face. Method: GeomAPI_ProjectPointOnSurf on the face's surface inside the parameter box of the face, the
   candidates classified against the face (BRepTopAdaptor_FClass2d); when the nearest candidate is outside the face,
   the nearest point of every boundary edge (as cadn_edge_project_points) and the candidates inside compete; when
   the projection finds nothing, BRepExtrema_DistShapeShape between the point and the face decides. This is exact for
   the bounded face and several times faster than BRepExtrema alone for points on or near the face, which is what
   projecting mesh nodes onto their face asks. */
CADN_API cadn_status CADN_CALL cadn_face_project_points(cadn_shape shape, int32_t face_id, int32_t count,
                                                        const double* points, double* closest, double* uv,
                                                        double* distances, int32_t* on_boundary);
/* The point of the edge nearest to each of count points, the edge bounded by its range (BRep_Tool::Range): the
   nearest of the extrema inside the range (GeomAPI_ProjectPointOnCurve) and the two ends; an edge without a 3D curve
   through BRepExtrema_DistShapeShape. closest: 3 per point, t: 1 per point, distances: 1 per point. */
CADN_API cadn_status CADN_CALL cadn_edge_project_points(cadn_shape shape, int32_t edge_id, int32_t count,
                                                        const double* points, double* closest, double* t,
                                                        double* distances);

/* BRepGProp: the length of an edge (LinearProperties), the area of a face (SurfaceProperties), the volume of a
   solid (VolumeProperties) - the "length", "area" and "volume" properties of the vis metadata */
CADN_API cadn_status CADN_CALL cadn_edge_get_length(cadn_shape shape, int32_t edge_id, double* length);
CADN_API cadn_status CADN_CALL cadn_face_get_area(cadn_shape shape, int32_t face_id, double* area);
CADN_API cadn_status CADN_CALL cadn_solid_get_volume(cadn_shape shape, int32_t solid_id, double* volume);

/* The minimum distance between two entities, of one shape or of two (BRepExtrema_DistShapeShape). point_a lies on
   entity a, point_b on entity b. A solid is a volume: a point or an entity inside it is at distance 0
   (inner_solution 1). num_of_solutions counts the pairs at the minimum; the first is returned. */
typedef struct cadn_distance
{
    double distance;
    double point_a[3];
    double point_b[3];
    int32_t num_of_solutions;
    int32_t inner_solution;
} cadn_distance;
CADN_API cadn_status CADN_CALL cadn_get_distance(cadn_shape shape_a, int32_t kind_a, int32_t id_a,
                                                 cadn_shape shape_b, int32_t kind_b, int32_t id_b,
                                                 cadn_distance* distance);

/* Where each of count points lies against a solid (BRepClass3d_SolidClassifier, the classifier built once per call).
   A point within tolerance of the boundary is on it; tolerance <= 0 takes Precision::Confusion (1e-7). */
typedef enum cadn_point_state { CADN_POINT_IN = 0, CADN_POINT_ON = 1, CADN_POINT_OUT = 2, CADN_POINT_UNKNOWN = 3 } cadn_point_state;
CADN_API cadn_status CADN_CALL cadn_solid_classify_points(cadn_shape shape, int32_t solid_id, int32_t count,
                                                          const double* points, double tolerance, int32_t* states);

/* ---------------------------------------------------------------------------------------------------------------
   Operations (phase 5, group 1). Each does what the NetGenMesher command named does to its input file and gives a
   cadn_result: the shapes it made, the side data the command writes into side files, and later the history (what
   every face and edge of the input became). The brep text of a result shape is byte for byte the output file of
   the command, where the command does only that operation. A result shape is the text read back, as PrePoMax reads
   the output file; only cadn_shape_write_step_file writes the shape as the operation made it, as STEP_ASSEMBLY does.
   --------------------------------------------------------------------------------------------------------------- */
typedef enum cadn_transform_type
{
    CADN_TRANSFORM_TRANSLATE = 0, CADN_TRANSFORM_ROTATE = 1, CADN_TRANSFORM_MIRROR = 2, CADN_TRANSFORM_SCALE = 3
} cadn_transform_type;
/* The transform definition file of BREP_TRANSFORM. translate: by direction, times the copy number; rotate: about
   the axis through point along direction by angle_deg, times the copy number; mirror: in the plane through point
   with normal direction; scale: about point by factors (equal factors keep the geometry exact). angle_deg is in
   degrees, as in the definition file. num_of_copies 0 makes the shape transformed once; n > 0 (translate and rotate
   only, or 1) makes n shapes, copy k moved k times. */
typedef struct cadn_transform
{
    int32_t struct_size;
    int32_t type;            /* cadn_transform_type */
    double point[3];
    double direction[3];
    double angle_deg;
    double factors[3];
    int32_t num_of_copies;
    int32_t reserved;
} cadn_transform;
/* BREP_TRANSFORM: max(1, num_of_copies) shapes, copy k at index k - 1 (the file <out>_000k.brep) */
CADN_API cadn_status CADN_CALL cadn_op_transform(cadn_shape shape, const cadn_transform* transform, cadn_result* result);
/* BREP_REVERSE_FACES: one shape with the faces of the ids complemented; an id no face has is skipped */
CADN_API cadn_status CADN_CALL cadn_op_reverse_faces(cadn_shape shape, const int32_t* face_ids, int32_t count,
                                                     cadn_result* result);
/* BREP_CONVERT_SOLID_TO_SHELL: one shape, a compound of the shells of every solid */
CADN_API cadn_status CADN_CALL cadn_op_solids_to_shells(cadn_shape shape, cadn_result* result);
/* BREP_CONVERT_SHELL_TO_SOLID: one shape, a compound of a solid for every closed free shell that makes a valid one */
CADN_API cadn_status CADN_CALL cadn_op_shells_to_solids(cadn_shape shape, cadn_result* result);
/* BREP_COMPOUND: the general fuse of the shapes, each solid listed once, as one shape; the side data
   CADN_ARRAY_SOLID_ORIGINS(_OFFSETS) are the .origins file. Fails with CADN_ERROR_OPERATION_FAILED when the fuse
   fails. */
CADN_API cadn_status CADN_CALL cadn_op_make_compound(const cadn_shape* shapes, int32_t count, cadn_result* result);
/* BREP_ASSEMBLY: the shapes gathered into one compound without a boolean operation, as one shape. STEP_ASSEMBLY is
   this followed by cadn_shape_write_step_file of the result. */
CADN_API cadn_status CADN_CALL cadn_op_make_assembly(const cadn_shape* shapes, int32_t count, cadn_result* result);
/* SAVE_BREP_AS_STEP: writes the shape as it is with STEPControl_Writer (AsIs), byte for byte the file of the exe
   but for the time of writing in the header. Each call writes with a controller of its own, so the products are
   numbered from 1 as in a process that writes one file. STEP writing uses global state of OpenCASCADE and is
   serialized inside the library. */
CADN_API cadn_status CADN_CALL cadn_shape_write_step_file(cadn_shape shape, const char* file_name);
/* The brep file of the shape: the bytes of cadn_shape_write_brep_text (LF line ends, as BRepTools::Write writes
   them), byte for byte the file NetGenMesher.exe writes */
CADN_API cadn_status CADN_CALL cadn_shape_write_brep_file(cadn_shape shape, const char* file_name);

/* Results */
typedef enum cadn_result_array
{
    /* For every solid of the compound, in explorer order, the solids of the inputs that hold it, numbered from 1
       over the solids of all inputs in the order given; 0 alone where no solid holds it (a line of .origins).
       The values of solid i are SOLID_ORIGINS[OFFSETS[i] .. OFFSETS[i + 1]); OFFSETS has one entry more than solids */
    CADN_ARRAY_SOLID_ORIGIN_OFFSETS = 0,
    CADN_ARRAY_SOLID_ORIGINS = 1,
    /* The number of solids the compound listed more than once and that were removed (one value) */
    CADN_ARRAY_REMOVED_REPEATED_SOLIDS = 2
} cadn_result_array;
CADN_API cadn_status CADN_CALL cadn_result_get_shape_count(cadn_result result, int32_t* count);
/* Moves shape index out of the result: the caller owns the handle and releases it. A shape is taken once; a second
   take of the same index gives CADN_ERROR_NOT_FOUND. */
CADN_API cadn_status CADN_CALL cadn_result_take_shape(cadn_result result, int32_t index, cadn_shape* shape);
/* Side data, library owned, valid until the result is released. An array the operation does not give: count 0,
   *values null, CADN_OK. */
CADN_API cadn_status CADN_CALL cadn_result_get_array(cadn_result result, int32_t array, const int32_t** values,
                                                     int64_t* count);
/* Releases the result and the shapes not taken */
CADN_API cadn_status CADN_CALL cadn_result_release(cadn_result result);

/* ---------------------------------------------------------------------------------------------------------------
   Visualization: what BREP_VISUALIZATION writes into a .vis
   --------------------------------------------------------------------------------------------------------------- */
/* linear_deflection: with relative 0 a length in model units, with relative 1 a fraction of the size of each edge
   (BRepMesh_IncrementalMesh's relative mode); angular_deflection in radians. Both must be positive. PrePoMax passes
   linear 0.01, relative 1, angular 0.26 by default (Settings.Meshing), as the command line does today. */
typedef struct cadn_vis_parameters
{
    int32_t struct_size; double linear_deflection; int32_t relative; double angular_deflection;
} cadn_vis_parameters;
/* Triangulates a fresh read of the shape's source text with its companion text applied - what BREP_VISUALIZATION
   does with the file holding the text and its .colors file - so the shape itself is never meshed and its brep text
   never gets triangles; builds the metadata and the face blocks. The text the exe prints for it (a face that could
   not be triangulated, the counts) goes to the log callback. progress is called with CADN_STAGE_TRIANGULATE 0 of 1
   and 1 of 1. A vis made here is released with cadn_vis_release. */
CADN_API cadn_status CADN_CALL cadn_vis_build(cadn_shape shape, const cadn_vis_parameters* parameters,
                                              cadn_progress_callback progress, void* user_data, cadn_vis* vis);
/* Releases a vis made by cadn_vis_build; the vis of an assembly part gives CADN_ERROR_INVALID_ARGUMENT (it is
   released with its assembly) */
CADN_API cadn_status CADN_CALL cadn_vis_release(cadn_vis vis);
/* The text of the .vis file from its first byte ("VIS file format: 2") up to and WITH the banner of the
   visualization section ("**********\nVisualization\n**********\n\n"), with LF line ends (the file on disk has CRLF):
   pmxcad::GetVisGeometryText. The companion lines (colours) are in it, last in their entity. length is the byte
   count without the terminating zero, which is present. Library owned, valid until the vis is released. */
CADN_API cadn_status CADN_CALL cadn_vis_get_geometry_text(cadn_vis vis, const char** text, int64_t* length);
/* Writes the .vis file, byte for byte the file BREP_VISUALIZATION writes (text mode, CRLF) */
CADN_API cadn_status CADN_CALL cadn_vis_write_file(cadn_vis vis, const char* file_name);

/* The same metadata as records: one entity per "<Kind> number:" block (kind a cadn_entity_kind, never a wire), its
   properties in file order (companion lines last). A property written as a word is text (one text value); one
   written as integers or reals is numeric (the integers as doubles); a companion line is numeric, with the name
   before its colon, when every value after the colon parses as a number, else text, its one value the whole line
   after the kind ("color: 1 0.5 0 1"). Numbers are the doubles written at 17 digits, so they parse back exactly. */
typedef struct cadn_vis_entity   { int32_t kind; int32_t id; int32_t first_property; int32_t num_of_properties; } cadn_vis_entity;
typedef struct cadn_vis_property { int32_t name; /* string offset */ int32_t is_text;
                                   int32_t first_value; int32_t num_of_values; /* into numbers or text_values */ } cadn_vis_property;
typedef struct cadn_vis_metadata
{
    int32_t format_version;              /* 2 */
    int32_t coordinate_system;           /* string offset, "global" */
    int32_t length_unit;                 /* string offset, "model" */
    int32_t num_of_entities;    const cadn_vis_entity*   entities;   /* solids, shells, faces, edges, vertices */
    int32_t num_of_properties;  const cadn_vis_property* properties;
    int32_t num_of_numbers;     const double*            numbers;
    int32_t num_of_text_values; const int32_t*           text_values; /* string offsets */
    int64_t strings_length;     const char*              strings;     /* zero terminated UTF-8 strings */
} cadn_vis_metadata;
CADN_API cadn_status CADN_CALL cadn_vis_get_metadata(cadn_vis vis, cadn_vis_metadata* metadata);

/* Triangulation as the .vis carries it. Blocks in file order: the faces of the solids, of the shells outside
   solids, then the free faces - a face shared by two solids comes twice. first_node, first_triangle and first_index
   are element indices (coordinates start at 3 * first_node). Node ids are 1..n inside their block, in order.
   Triangles as written, before VisFileReader swaps them for a Reversed face. One polyline per edge occurrence in
   the face (a seam comes twice; an edge without polygon shorter than 1e-9 has none). An edge without a polygon on
   the face's triangulation takes the node by node fallback of the exe, which can write the node id -1 (no node
   found); the arrays carry it as the .vis file does. triangulated 0: the face
   could not be triangulated - the file has its "Face mesh number" line only - and the block has 0 nodes, 0
   triangles and 0 polylines; triangulated 1 can still have 0 nodes. num_of_edges is the number the file writes in
   "Number of edge polylines:", the different edges of the face, which can differ from num_of_polylines. The two
   fields sit in what was padding of the draft, so the size and the other offsets did not change. */
typedef struct cadn_vis_face_block
{
    int32_t face_id;
    int32_t num_of_edges;                                       /* offset 4 */
    int64_t first_node;     int32_t num_of_nodes;
    int32_t triangulated;                                       /* offset 20 */
    int64_t first_triangle; int32_t num_of_triangles;
    int32_t first_polyline; int32_t num_of_polylines;
} cadn_vis_face_block;
typedef struct cadn_vis_polyline { int32_t edge_id; int64_t first_index; int32_t num_of_indices; } cadn_vis_polyline;
typedef struct cadn_vis_triangulation
{
    int32_t num_of_vertices;    const double* vertex_coordinates;   /* 3 per vmap vertex; id = index + 1 */
    int32_t num_of_face_blocks; const cadn_vis_face_block* face_blocks;
    int64_t num_of_nodes;       const double* node_coordinates;     /* 3 per node, located */
    int64_t num_of_triangles;   const int32_t* triangle_nodes;      /* 3 per triangle, block-local ids */
    int32_t num_of_polylines;   const cadn_vis_polyline* polylines;
    int64_t num_of_polyline_indices; const int32_t* polyline_nodes; /* block-local ids */
    int32_t num_of_fallback_edges;
    int32_t num_of_faces_without_triangulation;
} cadn_vis_triangulation;
CADN_API cadn_status CADN_CALL cadn_vis_get_triangulation(cadn_vis vis, cadn_vis_triangulation* triangulation);

/* ---------------------------------------------------------------------------------------------------------------
   Assembly import in one pass: STEP_/IGES_/BREP_ASSEMBLY_SPLIT_TO_COMPOUNDS, then for every compound part
   BREP_SPLIT_CLOSED_FACES and BREP_ASSEMBLY_SPLIT_TO_PARTS as Controller.ImportBrepCompoundPart runs them, and
   BREP_VISUALIZATION of every part that is not a compound - each step from the text the step before would have
   written, never from the shape in memory.

   Identity with the chain of processes:
   - The parts are planned by pmxcad::PlanAssemblyAsCompounds. A part's brep_text is the text the split command
     writes into that part's file (closed faces divided by num_of_split_faces, small edges dropped), its
     companion_text the .colors file (pmxcad::BuildCompanionText; empty when the part has no colour). The text is
     written once and never rewritten.
   - The vis of a part is built from a fresh read of exactly that text with its companion text, as
     BREP_VISUALIZATION reads the two files.
   - A compound part (CADN_PART_COMPOUND): with num_of_split_faces > 1 its text is read again and its closed
     faces divided as BREP_SPLIT_CLOSED_FACES does; the exe writes the result even when there was nothing to
     divide, so its brep_text is then the text written again from the read shape, not the text of the split
     file. With num_of_split_faces <= 1, or when the division throws (the exe exits 1 and PrePoMax keeps its
     input), brep_text is the split file's text byte for byte. The sub parts are planned by
     pmxcad::PlanAssemblyAsParts from a fresh read of that brep_text and written with no division (PrePoMax runs
     BREP_ASSEMBLY_SPLIT_TO_PARTS with a split count of 1): solids from solid_0002, then the shell groups from the
     number of solids on, no colours (companion_text empty). A sub part is never a compound. A compound has no vis.
   - legacy_name is the file stem after "<stem>_" exactly: "solid_0001", "compound_solid_0002", "shell_0003",
     five digits above 9999, a number taken again after a fuse that failed. PrePoMax orders the parts, and the sub
     parts of each compound, by legacy_name + ".brep", ordinal ignoring case, as Directory.GetFiles listed them.
   - The parts come in writing order: the top level parts as the split writes them, each compound followed at
     once by its sub parts (parent = the index of the compound).

   Threads and memory: the budget is the size of the default pool (cadn_init) when the call starts. STEP and IGES
   reading and the planning (with the fuses of connected solids) run first on the calling thread. Then the parts go
   through a pipeline: the calling thread makes them one after the other in their final order (the text and the
   colours of a part, and for a compound its division and its sub parts), budget worker threads visualize them
   (and pack them, for a package), and the calling thread hands each finished part on in order (to the assembly or
   into the package file) with its log. The calling thread and budget - 1 worker threads are busy, budget threads in
   all. At most 4 x budget parts are in flight; the producer waits when the window is full. Each part's meshing
   runs serially on its worker (pmxcad::Triangulate without parallelism; the pool is not touched). With a budget of
   1, or fewer planned parts than the budget, everything runs on the calling thread with the meshing parallel on the
   pool. Anything a worker thread throws is thrown again on the calling thread and fails the import cleanly (no
   assembly, no package). The source shape is freed when the last part is made. The bytes do not
   depend on the budget or the dispatch order. Each job reads its own text into its own shapes, so no topology is
   shared between threads.

   Failures: the import fails as a whole (a status, no assembly) only when the file cannot be read or planned. A
   part whose text cannot be made has its status and error set and no vis; the others arrive. A visualization that
   fails leaves the part status CADN_OK with vis null and error set, and its message goes to the log - PrePoMax
   then shows "Importing brep file failed." as it does when a visualization process fails. A compound whose sub
   parts cannot be made keeps status CADN_OK with 0 sub parts and error set.

   Environment: the shipped library reads one variable, the setting CADNATIVE_PACKAGE_COMPRESSION=0 or 1, which
   writes packages uncompressed or compressed (the reader handles both; any other value, or none, compresses).
   NetGenMesher.exe reads one more, the diagnostic CADNATIVE_FAULT_LOG (any value): every command loads
   cadNative.dll, and the count of fatal faults is printed to stderr at the exit ("CADNATIVE_FAULT_LOG: n"; -1
   with a note when the library has no counter).

   Test builds: the test hooks are compiled only into a build with CADNATIVE_TEST_HOOKS defined (MSBuild
   -p:CadTestHooks=true for PrePoMaxCad and cadNative); the shipped build reads none of these variables. Each is read
   at each use:
   - CADNATIVE_TEST_FAIL_PART=<legacy name>: the text of that part of an import fails;
   - CADNATIVE_TEST_FAIL_VIS=<legacy name>: its visualization fails;
   - CADNATIVE_TEST_SHUFFLE=<seed>: the workers take the visualizations in a random order;
   - CADNATIVE_TEST_FAULT=text:<name>, job:<name>, pool:<name>: an access violation while that part's text is
     made, in its visualization job, on a pool thread of its job; pack:<name>: a std::bad_alloc while it is packed;
     operation:command, operation:swallowed: an access violation in every cadn_op_run, raised or caught there;
     operation:late: one in TKTestLateFault.dll, loaded beside the library at that moment and caught; enumerate:
     the list of the modules is taken as failed, so the fault counter is not installed;
   - PMXCAD_TEST_FORCE_POLYLINE_FALLBACK=1 or 2 (PrePoMaxCad, the exe and the library): the node by node polyline
     fallback for every edge, 2 as if the face had no nodes (node ids -1).

   Log: the text the commands print for these steps (the STEP and IGES colour lines, division warnings, the lines
   of the visualization, a face that could not be triangulated) goes to the log callback on the calling thread,
   part after part in the order of the list, never interleaved. The lines the commands print about their files
   ("Successfully loaded ... File: <path>") are not repeated.

   Progress: called on the calling thread with CADN_STAGE_READ (0 of 1, 1 of 1), CADN_STAGE_PARTS (0 of the
   planned parts when the plan is made) and CADN_STAGE_TRIANGULATE (parts finished, of all parts when that is known
   in advance - no compound among them - else of 0). A non-zero
   return cancels: the running visualizations finish, no new one starts, and the call returns CADN_ERROR_CANCELLED
   without an assembly.
   --------------------------------------------------------------------------------------------------------------- */
typedef enum cadn_file_kind { CADN_FILE_STEP = 0, CADN_FILE_IGES = 1, CADN_FILE_BREP = 2 } cadn_file_kind;
typedef enum cadn_part_kind
{
    CADN_PART_SOLID = 0,            /* <stem>_solid_NNNN */
    CADN_PART_COMPOUND = 1,         /* <stem>_compound_solid_NNNN, no vis; its sub parts follow with parent set */
    CADN_PART_SHELL = 2,            /* <stem>_shell_NNNN */
    CADN_PART_COMPOUND_SOLID = 3,   /* a solid of a compound: solid_NNNN from 0002, as BREP_ASSEMBLY_SPLIT_TO_PARTS */
    CADN_PART_COMPOUND_SHELL = 4,   /* a shell group of a compound: shell_NNNN */
    CADN_PART_FACE = 5              /* <stem>_face_N, a free face; never made today (every free face gets a shell) */
} cadn_part_kind;
typedef struct cadn_import_options
{
    int32_t struct_size;
    int32_t file_kind;              /* cadn_file_kind; ignored by the compound import (always BREP) */
    int32_t num_of_split_faces;     /* NumOfAutomaticSplitFaces; also applied to every compound as a whole */
    int32_t close_shells;           /* 1 for STEP and IGES, 0 for BREP, as the commands do */
    int32_t build_visualization;    /* 0: no vis is built (vis null, error null) */
    cadn_vis_parameters vis;
} cadn_import_options;
typedef struct cadn_part_info
{
    int32_t kind;                   /* cadn_part_kind */
    int32_t number;                 /* the NNNN of the file name the process would have written */
    int32_t parent;                 /* index of the compound part, -1 */
    int32_t status;                 /* CADN_OK, or the error of this part alone */
    const char* legacy_name;        /* "solid_0001", "compound_solid_0002"... */
    const char* brep_text;      int64_t brep_text_length;      /* what CADFileDataFromFile stores; LF line ends */
    const char* companion_text; int64_t companion_text_length; /* the .colors file, LF, length 0 when none */
    cadn_vis vis;                   /* owned by the assembly; null for a compound, a failed part or no visualization */
    const char* error;              /* UTF-8, null when there is no error */
} cadn_part_info;
/* Imports a STEP, IGES or BREP file into an assembly in memory. Strings and arrays of a part, and its vis, live until
   the assembly is released or the part is unloaded.
   Reading a foreign file runs OpenCASCADE on data it has not seen; by gate B this call belongs in the worker
   process (NetGenMesher.exe CAD_IMPORT_PACKAGE), not in PrePoMax. */
CADN_API cadn_status CADN_CALL cadn_assembly_import(const char* file_name, const cadn_import_options* options,
                                                    cadn_progress_callback progress, void* user_data,
                                                    cadn_assembly* assembly);
/* Imports one brep as one compound part, as Controller.ImportBrepCompoundPart does: part 0 is the compound (kind
   CADN_PART_COMPOUND, legacy_name "compound", number 0), its sub parts follow with parent 0. The text may have LF
   or CRLF line ends; the compound keeps the given bytes when nothing is divided. */
CADN_API cadn_status CADN_CALL cadn_assembly_import_compound_text(const char* text, int64_t length,
                                                                  const cadn_import_options* options,
                                                                  cadn_progress_callback progress, void* user_data,
                                                                  cadn_assembly* assembly);
CADN_API cadn_status CADN_CALL cadn_assembly_import_compound_file(const char* file_name,
                                                                  const cadn_import_options* options,
                                                                  cadn_progress_callback progress, void* user_data,
                                                                  cadn_assembly* assembly);
/* One brep file as one part, without splitting: kind CADN_PART_SOLID when it has a solid, else CADN_PART_SHELL,
   number 1, legacy_name "part", brep_text the bytes of the file, companion_text the <stem>.colors file beside it
   (LF) when read_companion is 1 and it exists, and the vis of BREP_VISUALIZATION of the two files. What the worker
   command CAD_VIS_PACKAGE answers when a stored shape is triangulated again. */
CADN_API cadn_status CADN_CALL cadn_assembly_import_part_file(const char* file_name, int32_t read_companion,
                                                              const cadn_import_options* options,
                                                              cadn_progress_callback progress, void* user_data,
                                                              cadn_assembly* assembly);
/* The same three imports written straight into a package file, part after part as each is done, so the memory is
   that of the source and a window of parts, not of the assembly; no assembly is made. The worker commands call
   these. On failure or cancel the incomplete file is deleted. */
CADN_API cadn_status CADN_CALL cadn_package_import(const char* file_name, const cadn_import_options* options,
                                                   cadn_progress_callback progress, void* user_data,
                                                   const char* package_file_name);
CADN_API cadn_status CADN_CALL cadn_package_import_compound_file(const char* file_name,
                                                                 const cadn_import_options* options,
                                                                 cadn_progress_callback progress, void* user_data,
                                                                 const char* package_file_name);
CADN_API cadn_status CADN_CALL cadn_package_import_part_file(const char* file_name, int32_t read_companion,
                                                             const cadn_import_options* options,
                                                             cadn_progress_callback progress, void* user_data,
                                                             const char* package_file_name);
CADN_API cadn_status CADN_CALL cadn_assembly_get_part_count(cadn_assembly assembly, int32_t* count);
/* The light data of a part without loading its heavy data: the strings live until the assembly is released */
typedef struct cadn_part_summary
{
    int32_t kind;
    int32_t number;
    int32_t parent;
    int32_t status;
    const char* legacy_name;
    const char* error;              /* null when there is no error */
    int64_t brep_text_length;
    int64_t companion_text_length;
    int32_t has_vis;
    int32_t loaded;                 /* 1 while the heavy data is in memory */
} cadn_part_summary;
CADN_API cadn_status CADN_CALL cadn_assembly_get_part_summary(cadn_assembly assembly, int32_t index,
                                                              cadn_part_summary* summary);
/* Heavy data (brep text, companion text, vis) of an assembly read from a package is loaded per part on demand: by
   cadn_assembly_load_part, or by cadn_assembly_get_part, which loads the part when it is not loaded. Loading reads
   the part's block, checks its checksum and every length and range, and makes its vis (a new vis handle each time
   it is loaded). cadn_assembly_unload_part frees the heavy data and the vis handle; a pointer cadn_assembly_get_part
   gave for the part is invalid afterwards. Different parts may be loaded, read and unloaded on different threads at
   once; one part is used by one thread at a time. A part of an assembly made in memory is loaded from the start and
   cannot be loaded again once unloaded (CADN_ERROR_NOT_FOUND). */
CADN_API cadn_status CADN_CALL cadn_assembly_load_part(cadn_assembly assembly, int32_t index);
CADN_API cadn_status CADN_CALL cadn_assembly_unload_part(cadn_assembly assembly, int32_t index);
CADN_API cadn_status CADN_CALL cadn_assembly_get_part(cadn_assembly assembly, int32_t index, cadn_part_info* part);
/* The worker's one binary answer: every part with its texts, error and vis (geometry text and triangulation; a vis
   of a package has no metadata records, cadn_vis_get_metadata gives CADN_ERROR_NOT_FOUND for it). Format "PMXCADPK",
   version 2, little endian, described in cad_package_format.txt beside this header: the part blocks in part order,
   each with its own CRC-32 and zlib compressed, then an index of the light data of every part, then the header is
   written over the start. read_package reads and checks the header and the index (magic, version, checksums,
   lengths, the place of every block) without the blocks and fails with CADN_ERROR_FILE on a missing, truncated or
   corrupt file; a block is checked when its part is loaded. The file must stay in place while the assembly lives.
   write_package writes an assembly (in memory or read) in the same format, into <file>.tmp that is moved over the
   file when it is finished, so a failed write leaves the old file as it was; writing an assembly read from a
   package over that package gives CADN_ERROR_INVALID_ARGUMENT. */
CADN_API cadn_status CADN_CALL cadn_assembly_write_package(cadn_assembly assembly, const char* file_name);
CADN_API cadn_status CADN_CALL cadn_assembly_read_package(const char* file_name, cadn_assembly* assembly);
/* Releases the assembly with the vis of its parts */
CADN_API cadn_status CADN_CALL cadn_assembly_release(cadn_assembly assembly);

#ifdef __cplusplus
}
#endif
#endif
