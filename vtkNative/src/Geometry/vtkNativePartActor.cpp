// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
#include "vtkNativePartActor.h"
#include "vtkNativeError.h"

#include <vtkCallbackCommand.h>
#include <vtkCamera.h>
#include <vtkCellArray.h>
#include <vtkCellData.h>
#include <vtkCellType.h>
#include <vtkCellTypes.h>
#include <vtkDataSetMapper.h>
#include <vtkDoubleArray.h>
#include <vtkFloatArray.h>
#include <vtkIdList.h>
#include <vtkIdTypeArray.h>
#include <vtkMath.h>
#include <vtkNew.h>
#include <vtkObjectFactory.h>
#include <vtkOpenGLPolyDataMapper.h>
#include <vtkOpenGLHelper.h>
#include <vtkOpenGLVertexBufferObject.h>
#include <vtkOpenGLVertexBufferObjectGroup.h>
#include <vtkShader.h>
#include <vtkShaderProgram.h>
#include <vtkOpenGLShaderProperty.h>
#include <vtkPointData.h>
#include <vtkPoints.h>
#include <vtkPolyDataMapper.h>
#include <vtkPolyDataNormals.h>
#include <vtkProperty.h>
#include <vtkReverseSense.h>
#include <vtkTransformFilter.h>
#include <vtkTransformPolyDataFilter.h>
#include <vtkUniforms.h>
#include <vtkUnsignedCharArray.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <utility>
#include <emmintrin.h>
#include <vector>

namespace vtkn
{
    void CheckMesh(const vtkn_mesh& mesh, const char* meshName)
    {
        std::string name(meshName);
        if (mesh.point_count < 0 || mesh.cells_length < 0 || mesh.cell_count < 0)
            throw Error(VTKN_ERROR_INVALID_ARGUMENT, "The counts of the " + name + " must not be negative.");
        if (mesh.point_count > 0 && mesh.coordinates == nullptr)
            throw Error(VTKN_ERROR_INVALID_ARGUMENT, "The " + name + " has points but no coordinates.");
        if (mesh.cell_count > 0 && (mesh.cells == nullptr || mesh.cell_types == nullptr))
            throw Error(VTKN_ERROR_INVALID_ARGUMENT, "The " + name + " has cells but no cell data.");
        int cellsRead = 0;
        for (int i = 0; i < mesh.cells_length; cellsRead++)
        {
            int count = mesh.cells[i];
            if (count <= 0 || i + count >= mesh.cells_length)
                throw Error(VTKN_ERROR_INVALID_ARGUMENT, "A cell of the " + name + " ends inside the cell array.");
            for (int j = 1; j <= count; j++)
            {
                int id = mesh.cells[i + j];
                if (id < 0 || id >= mesh.point_count)
                    throw Error(VTKN_ERROR_INVALID_ARGUMENT, "A cell of the " + name + " refers to a missing point.");
            }
            i += count + 1;
        }
        if (cellsRead != mesh.cell_count)
            throw Error(VTKN_ERROR_INVALID_ARGUMENT, "The cells of the " + name + " do not match its cell types.");
    }

    namespace
    {
        double DistanceSquared(const double* coordinates, int a, int b)
        {
            double dx = coordinates[3 * b] - coordinates[3 * a];
            double dy = coordinates[3 * b + 1] - coordinates[3 * a + 1];
            double dz = coordinates[3 * b + 2] - coordinates[3 * a + 2];
            return dx * dx + dy * dy + dz * dz;
        }

        // Both diagonal choices preserve the boundary winding. Equal lengths use the second split.
        constexpr int QuadTriangles[2][6][3] = {
            { {7,0,4}, {7,4,6}, {7,6,3}, {5,4,1}, {5,6,4}, {5,2,6} },
            { {4,7,0}, {4,5,7}, {4,1,5}, {6,5,2}, {6,7,5}, {6,3,7} }
        };

        int ShorterDiagonal(const double* coordinates, const int32_t* n)
        {
            return DistanceSquared(coordinates, n[4], n[6]) < DistanceSquared(coordinates, n[5], n[7]) ? 0 : 1;
        }

        void InsertTriangle(vtkCellArray* polys, std::vector<int>* polyCellIds, int cellId, int a, int b, int c)
        {
            vtkIdType ids[3] = { a, b, c };
            polys->InsertNextCell(3, ids);
            if (polyCellIds) polyCellIds->push_back(cellId);
        }

        // VTK 9 lights every fragment with the direction from that fragment to the eye, also under the parallel
        // projection PrePoMax uses, while VTK 5.8 lit with a viewer at infinity. With the camera just outside the
        // model, as PrePoMax places it, the local viewer moves the specular highlight across a flat face, so the
        // view direction is put back to the one of a parallel projection
        void UseInfiniteViewer(vtkActor* actor)
        {
            vtkOpenGLShaderProperty* shaderProperty = vtkOpenGLShaderProperty::SafeDownCast(actor->GetShaderProperty());
            if (shaderProperty == nullptr) return;
            shaderProperty->AddFragmentShaderReplacement("normalize(-vertexVC.xyz)", false, "vec3(0.0, 0.0, 1.0)", true);
        }

        // The edges are translucent and drawn in the translucent pass after every face, as VTK 5.8 drew them: they
        // blend over the face that is in front, the color of a selected surface drawn on the part among them. The
        // renderers blend in the multisampled frame (no order independent translucency), so they stay smooth
        void SetEdgeLine(vtkActor* actor, double width, double opacity)
        {
            vtkProperty* property = actor->GetProperty();
            property->SetColor(0, 0, 0);
            property->SetLighting(false);
            property->SetLineWidth(static_cast<float>(width));
            property->SetOpacity(opacity);
        }

        // The values once each in ascending order
        template <typename T>
        void SortUnique(std::vector<T>& values)
        {
            std::sort(values.begin(), values.end());
            values.erase(std::unique(values.begin(), values.end()), values.end());
        }

        // Whether no two triangles run along an edge in the same direction, which is how the triangles of a surface
        // that all face the same side meet
        bool AreTrianglesOrientedConsistently(vtkPolyData* polyData)
        {
            vtkCellArray* polys = polyData->GetPolys();
            std::vector<std::uint64_t> edges;
            edges.reserve(3 * static_cast<size_t>(polys->GetNumberOfCells()));
            vtkNew<vtkIdList> cellPointIds;
            vtkIdType count = 0;
            const vtkIdType* ids = nullptr;
            for (vtkIdType i = 0; i < polys->GetNumberOfCells(); i++)
            {
                polys->GetCellAtId(i, count, ids, cellPointIds);
                if (count != 3) return false;
                for (int j = 0; j < 3; j++)
                {
                    std::uint64_t from = static_cast<std::uint64_t>(ids[j]);
                    std::uint64_t to = static_cast<std::uint64_t>(ids[(j + 1) % 3]);
                    edges.push_back((from << 32) | to);
                }
            }
            std::sort(edges.begin(), edges.end());
            return std::adjacent_find(edges.begin(), edges.end()) == edges.end();
        }

        template<class T, class Triangle>
        void AccumulateNormal(const T* xyz, const Triangle& triangle, float* sums)
        {
            // Match vtkPolygon on float points: subtract the first vertex before widening to double.
            const T* origin = xyz + 3LL * triangle[0];
            const T* b = xyz + 3LL * triangle[1];
            const T* c = xyz + 3LL * triangle[2];
            double u[3], v[3], normal[3];
            for (int j = 0; j < 3; j++)
            {
                u[j] = b[j] - origin[j];
                v[j] = c[j] - origin[j];
            }
            vtkMath::Cross(u, v, normal);
            vtkMath::Normalize(normal);
            for (int k = 0; k < 3; k++)
            {
                float* sum = sums + 3LL * triangle[k];
                for (int j = 0; j < 3; j++) sum[j] += static_cast<float>(normal[j]);
            }
        }

        void NormalizeNormals(vtkFloatArray* normals)
        {
            float* sums = normals->GetPointer(0);
            for (vtkIdType i = 0; i < normals->GetNumberOfTuples(); i++)
            {
                float* sum = sums + 3 * i;
                float length = vtkMath::Norm(sum);
                if (length == 0) continue;
                float scale = 1.0f / length;
                for (int j = 0; j < 3; j++) sum[j] *= scale;
            }
        }

        // The point normals of smooth shading: those of vtkPolyDataNormals without splitting, which would change the
        // topology. The filter first turns the triangles that run against their neighbors, through a pipeline of
        // three filters that took most of the time of adding a small surface, and a model has thousands of them.
        // Triangles that are oriented consistently have none to turn, so the functions the filter computes its
        // normals with give the same normals without the pipeline
        vtkSmartPointer<vtkDataArray> ComputePointNormals(vtkPolyData* polyData, const bool* oriented = nullptr)
        {
            if (!polyData->GetNumberOfPolys() && !polyData->GetNumberOfStrips())
                return polyData->GetPointData()->GetNormals();
            if (polyData->GetNumberOfPolys() > 0 && polyData->GetNumberOfStrips() == 0 &&
                polyData->GetPointData()->GetNormals() == nullptr && polyData->GetCellData()->GetNormals() == nullptr &&
                (oriented ? *oriented : AreTrianglesOrientedConsistently(polyData)))
            {
                // Accumulate in cell order as for animation, without allocating cell normals or point links.
                auto* points = vtkDoubleArray::SafeDownCast(polyData->GetPoints()->GetData());
                if (points && polyData->GetNumberOfCells() == polyData->GetNumberOfPolys())
                {
                    auto normals = vtkSmartPointer<vtkFloatArray>::New();
                    normals->SetNumberOfComponents(3);
                    normals->SetNumberOfTuples(polyData->GetNumberOfPoints());
                    float* sums = normals->GetPointer(0);
                    std::fill_n(sums, normals->GetNumberOfValues(), 0.0f);
                    vtkCellArray* polys = polyData->GetPolys();
                    vtkNew<vtkIdList> storage;
                    const double* xyz = points->GetPointer(0);
                    for (vtkIdType i = 0; i < polys->GetNumberOfCells(); i++)
                    {
                        vtkIdType size;
                        const vtkIdType* ids;
                        polys->GetCellAtId(i, size, ids, storage);
                        AccumulateNormal(xyz, ids, sums);
                    }
                    NormalizeNormals(normals);
                    return normals;
                }
                // The cells and the links the functions build stay with a copy
                vtkNew<vtkPolyData> copy;
                copy->ShallowCopy(polyData);
                vtkSmartPointer<vtkFloatArray> cellNormals = vtkPolyDataNormals::GetCellNormals(copy);
                return vtkPolyDataNormals::GetPointNormals(copy, cellNormals, 1.0);
            }
            vtkNew<vtkPolyDataNormals> normalGenerator;
            normalGenerator->SetInputData(polyData);
            normalGenerator->SplittingOff();
            normalGenerator->ComputePointNormalsOn();
            normalGenerator->ComputeCellNormalsOff();
            normalGenerator->Update();
            return normalGenerator->GetOutput()->GetPointData()->GetNormals();
        }

        vtkSmartPointer<vtkIdTypeArray> ToIdArray(const std::vector<int>& values)
        {
            vtkSmartPointer<vtkIdTypeArray> array = vtkSmartPointer<vtkIdTypeArray>::New();
            array->SetNumberOfValues(static_cast<vtkIdType>(values.size()));
            for (size_t i = 0; i < values.size(); i++) array->SetValue(static_cast<vtkIdType>(i), values[i]);
            return array;
        }
    }

    // VTK 9 numbers the cells of a poly data vertices first, then lines, then polygons, whatever order they were
    // inserted in (VTK 5.8 kept the insertion order), so the cell ids are collected per kind and joined that way
    void BuildPolyData(const vtkn_mesh& mesh, bool extractEdges, vtkSmartPointer<vtkPolyData>& polyActor,
                       vtkSmartPointer<vtkPolyData>& polyEdges, std::vector<int>* sourceCells)
    {
        polyActor = vtkSmartPointer<vtkPolyData>::New();
        polyEdges = vtkSmartPointer<vtkPolyData>::New();
        //
        vtkNew<vtkDoubleArray> coordinates;
        coordinates->SetNumberOfComponents(3);
        coordinates->SetNumberOfTuples(mesh.point_count);
        if (mesh.point_count > 0)
            std::memcpy(coordinates->GetPointer(0), mesh.coordinates, sizeof(double) * 3 * static_cast<size_t>(mesh.point_count));
        vtkNew<vtkPoints> points;
        points->SetData(coordinates);
        polyActor->SetPoints(points);
        polyEdges->SetPoints(points);
        //
        vtkNew<vtkCellArray> verts;
        vtkNew<vtkCellArray> lines;
        vtkNew<vtkCellArray> polys;
        std::vector<int> vertCellIds;
        std::vector<int> lineCellIds;
        std::vector<int> polyCellIds;
        std::vector<int>* triangleIds = mesh.cell_ids ? &polyCellIds : nullptr;
        std::vector<int> vertSources;
        std::vector<int> lineSources;
        std::vector<int> polySources;
        std::vector<int> uniqueVertexIds;
        std::vector<std::pair<int, int>> uniqueEdgeCells;
        std::vector<std::array<int, 3>> uniquePolyEdgeCells;
        //
        const int32_t* cell = mesh.cells;
        for (int i = 0; i < mesh.cell_count; i++)
        {
            int count = cell[0];
            const int32_t* n = cell + 1;
            int cellType = mesh.cell_types[i];
            int cellId = mesh.cell_ids != nullptr ? mesh.cell_ids[i] : i;
            cell += count + 1;
            //
            bool isVertex = cellType == VTK_VERTEX;
            bool isEdge = cellType == VTK_LINE || cellType == VTK_QUADRATIC_EDGE;
            bool isSurface = cellType == VTK_TRIANGLE || cellType == VTK_QUAD || cellType == VTK_QUADRATIC_TRIANGLE ||
                             cellType == VTK_QUADRATIC_QUAD;
            // Cell edges
            if (extractEdges)
            {
                if (isEdge) uniqueVertexIds.insert(uniqueVertexIds.end(), n, n + count);
                else if (cellType == VTK_TRIANGLE || cellType == VTK_QUAD)
                {
                    int corners = cellType == VTK_TRIANGLE ? 3 : 4;
                    for (int j = 0; j < corners; j++)
                    {
                        int id1 = n[j];
                        int id2 = n[(j + 1) % corners];
                        uniqueEdgeCells.push_back(std::make_pair(std::min(id1, id2), std::max(id1, id2)));
                    }
                }
                else if (cellType == VTK_QUADRATIC_TRIANGLE || cellType == VTK_QUADRATIC_QUAD)
                {
                    int corners = cellType == VTK_QUADRATIC_TRIANGLE ? 3 : 4;
                    for (int j = 0; j < corners; j++)
                    {
                        int id1 = n[j];
                        int id2 = n[j + corners];
                        int id3 = n[(j + 1) % corners];
                        if (id1 < id3) uniquePolyEdgeCells.push_back({ id1, id2, id3 });
                        else uniquePolyEdgeCells.push_back({ id3, id2, id1 });
                    }
                }
            }
            // Cells
            if (isVertex)
            {
                vtkIdType id = n[0];
                verts->InsertNextCell(1, &id);
                if (mesh.cell_ids) vertCellIds.push_back(cellId);
                if (sourceCells) vertSources.push_back(i);
            }
            else if (isEdge)
            {
                if (cellType == VTK_LINE)
                {
                    vtkIdType ids[2] = { n[0], n[1] };
                    lines->InsertNextCell(2, ids);
                    if (mesh.cell_ids) lineCellIds.push_back(cellId);
                    if (sourceCells) lineSources.push_back(i);
                }
                else
                {
                    vtkIdType first[2] = { n[0], n[2] };
                    vtkIdType second[2] = { n[2], n[1] };
                    lines->InsertNextCell(2, first);
                    lines->InsertNextCell(2, second);
                    if (mesh.cell_ids) lineCellIds.push_back(cellId);
                    if (mesh.cell_ids) lineCellIds.push_back(cellId);
                    if (sourceCells) lineSources.push_back(i);
                    if (sourceCells) lineSources.push_back(i);
                }
            }
            else if (isSurface)
            {
                if (cellType == VTK_TRIANGLE) InsertTriangle(polys, triangleIds, cellId, n[0], n[1], n[2]);
                else if (cellType == VTK_QUAD)
                {
                    InsertTriangle(polys, triangleIds, cellId, n[0], n[1], n[2]);
                    InsertTriangle(polys, triangleIds, cellId, n[0], n[2], n[3]);
                }
                else if (cellType == VTK_QUADRATIC_TRIANGLE)
                {
                    InsertTriangle(polys, triangleIds, cellId, n[0], n[3], n[5]);
                    InsertTriangle(polys, triangleIds, cellId, n[3], n[4], n[5]);
                    InsertTriangle(polys, triangleIds, cellId, n[3], n[1], n[4]);
                    InsertTriangle(polys, triangleIds, cellId, n[5], n[4], n[2]);
                }
                else
                {
                    for (const auto& t : QuadTriangles[ShorterDiagonal(mesh.coordinates, n)])
                        InsertTriangle(polys, triangleIds, cellId, n[t[0]], n[t[1]], n[t[2]]);
                }
            }
            if (isSurface && sourceCells) polySources.resize(static_cast<size_t>(polys->GetNumberOfCells()), i);
            if (!isVertex && !isEdge && !isSurface)
                throw Error(VTKN_ERROR_INVALID_ARGUMENT, "A cell type of the part is not supported: " +
                                                          std::to_string(cellType));
        }
        polyActor->SetVerts(verts);
        polyActor->SetLines(lines);
        polyActor->SetPolys(polys);
        if (sourceCells != nullptr)
        {
            sourceCells->clear();
            sourceCells->insert(sourceCells->end(), vertSources.begin(), vertSources.end());
            sourceCells->insert(sourceCells->end(), lineSources.begin(), lineSources.end());
            sourceCells->insert(sourceCells->end(), polySources.begin(), polySources.end());
        }
        //
        if (extractEdges)
        {
            SortUnique(uniqueVertexIds);
            SortUnique(uniqueEdgeCells);
            SortUnique(uniquePolyEdgeCells);
            vtkNew<vtkCellArray> edgeVerts;
            vtkNew<vtkCellArray> edgeLines;
            for (int vertexId : uniqueVertexIds)
            {
                vtkIdType id = vertexId;
                edgeVerts->InsertNextCell(1, &id);
            }
            for (const auto& edge : uniqueEdgeCells)
            {
                vtkIdType ids[2] = { edge.first, edge.second };
                edgeLines->InsertNextCell(2, ids);
            }
            for (const auto& edge : uniquePolyEdgeCells)
            {
                vtkIdType ids[3] = { edge[0], edge[1], edge[2] };
                edgeLines->InsertNextCell(3, ids);
            }
            polyEdges->SetVerts(edgeVerts);
            polyEdges->SetLines(edgeLines);
        }
        // Global ids, which the picking of slice C reads
        if (mesh.point_ids != nullptr)
        {
            std::vector<int> pointIds(mesh.point_ids, mesh.point_ids + mesh.point_count);
            vtkSmartPointer<vtkIdTypeArray> ids = ToIdArray(pointIds);
            polyActor->GetPointData()->SetGlobalIds(ids);
        }
        if (mesh.cell_ids != nullptr)
        {
            std::vector<int> cellIds;
            cellIds.reserve(vertCellIds.size() + lineCellIds.size() + polyCellIds.size());
            cellIds.insert(cellIds.end(), vertCellIds.begin(), vertCellIds.end());
            cellIds.insert(cellIds.end(), lineCellIds.begin(), lineCellIds.end());
            cellIds.insert(cellIds.end(), polyCellIds.begin(), polyCellIds.end());
            polyActor->GetCellData()->SetGlobalIds(ToIdArray(cellIds));
        }
    }


    vtkn_part_style DefaultStyle()
    {
        vtkn_part_style style = {};
        style.ambient = 0.5;
        style.diffuse = 0.5;
        style.line_width = 1;
        style.node_size = 1;
        style.backface_culling = 1;
        style.lighting = 1;
        style.use_global_lighting = 1;
        style.use_edge_visibility = 1;
        style.visible = 1;
        style.layer = VTKN_LAYER_BASE;
        style.representation = VTKN_REPRESENTATION_UNKNOWN;
        style.section_view_possible = 1;
        return style;
    }

    PartActor::PartActor(const vtkn_part_style& style, const vtkn_mesh& geometry, const vtkn_mesh* modelEdges,
                         const vtkn_mesh* modelEdgesToDraw)
        : Style(style)
    {
        CheckMesh(geometry, "part geometry");
        if (modelEdges != nullptr) CheckMesh(*modelEdges, "model edges");
        if (modelEdgesToDraw != nullptr) CheckMesh(*modelEdgesToDraw, "model edges to draw");
        // vtkMaxActor(data, false, createNodalActor): a geometry without cells is drawn as its nodes
        bool nodal = style.nodal || (geometry.cell_count == 0 && geometry.point_count > 0);
        if (nodal) CreateNodal(geometry);
        else CreateFromMesh(geometry, modelEdges, modelEdgesToDraw);
        ApplyStyleSizes();
        UpdateColor();
        // VTK 5.8 drew smoothed points as flat round dots; VTK 9 has no point smoothing and draws squares, so the
        // nodes are drawn as sphere imposters without lighting, which are flat round dots
        Geometry->GetProperty()->SetLighting(style.lighting != 0 && !nodal);
    }

    PartActor::PartActor(const vtkn_part_style& style, vtkPolyData* polyData) : Style(style)
    {
        vtkNew<vtkDataSetMapper> mapper;
        mapper->SetInputData(polyData);
        CreateFromMapper(mapper);
    }

    PartActor::PartActor(const vtkn_part_style& style, vtkAlgorithmOutput* output) : Style(style)
    {
        vtkNew<vtkPolyDataMapper> mapper;
        mapper->SetInputConnection(output);
        mapper->ScalarVisibilityOff();
        CreateFromMapper(mapper);
    }

    PartActor::PartActor(const vtkn_part_style& style, vtkPolyData* faces, vtkPolyData* elementEdges,
                         vtkPolyData* modelEdges, const PartActor& part)
        : Style(style)
    {
        vtkNew<vtkPolyDataMapper> mapper;
        mapper->SetInputData(faces);
        // The skin of a surface that is not a part covers the part as that surface did (see CreateFromMesh)
        if (!part.Style.is_a_part) mapper->SetRelativeCoincidentTopologyPolygonOffsetParameters(-0.5, -1);
        Geometry = vtkSmartPointer<vtkActor>::New();
        Geometry->SetMapper(mapper);
        Geometry->PickableOff();
        UseInfiniteViewer(Geometry);
        // Faces that carry the element ids are picked like the part surface they stand for
        if (faces->GetNumberOfPolys() > 0 && faces->GetCellData()->GetGlobalIds() != nullptr)
        {
            CellLocator = vtkSmartPointer<vtkCellLocator>::New();
            CellLocator->SetDataSet(faces);
        }
        vtkDataArray* scalars = faces->GetPointData()->GetArray("scalars");
        PointScalars = vtkFloatArray::SafeDownCast(scalars);
        // Faces of elements colored by the part's color table keep the colors of their elements
        vtkFloatArray* cellColors = vtkFloatArray::SafeDownCast(faces->GetCellData()->GetArray(SectionViewCellColorsName));
        if (cellColors != nullptr && !part.ColorTable.empty() &&
            cellColors->GetNumberOfTuples() == faces->GetNumberOfCells())
        {
            faces->GetCellData()->SetScalars(cellColors);
            CellScalars = cellColors;
            ColorTable = part.ColorTable;
        }
        HasExtremeNodes = part.HasExtremeNodes;
        Extremes = part.Extremes;
        vtkPolyData* edges[2] = { elementEdges, modelEdges };
        vtkSmartPointer<vtkActor>* actors[2] = { &ElementEdges, &ModelEdges };
        for (int i = 0; i < 2; i++)
        {
            if (!edges[i]) continue;
            vtkNew<vtkPolyDataMapper> edgesMapper;
            edgesMapper->SetInputData(edges[i]);
            *actors[i] = vtkSmartPointer<vtkActor>::New();
            (*actors[i])->SetMapper(edgesMapper);
            (*actors[i])->PickableOff();
        }
        ApplyStyleSizes();
        UpdateColor();
        Geometry->GetProperty()->SetLighting(style.lighting != 0);
    }

    namespace
    {
        // Port of TransformActor: the transformed data of an actor, its cells reversed by a mirror so that their
        // front faces stay outside
        vtkSmartPointer<vtkActor> TransformActor(vtkActor* source, vtkTransform* transform, bool polyDataMapper)
        {
            vtkPolyData* polyData = vtkPolyData::SafeDownCast(source->GetMapper()->GetInput());
            vtkNew<vtkTransformPolyDataFilter> transformFilter;
            transformFilter->SetInputData(polyData);
            transformFilter->SetTransform(transform);
            transformFilter->Update();
            vtkSmartPointer<vtkPolyData> output = vtkSmartPointer<vtkPolyData>::New();
            double scale[3];
            transform->GetScale(scale);
            if (scale[0] < 0 || scale[1] < 0 || scale[2] < 0)
            {
                vtkNew<vtkReverseSense> reverseSense;
                reverseSense->SetInputConnection(transformFilter->GetOutputPort());
                reverseSense->ReverseNormalsOff();
                reverseSense->ReverseCellsOn();
                reverseSense->Update();
                output->DeepCopy(reverseSense->GetOutput());
            }
            else output->DeepCopy(transformFilter->GetOutput());
            vtkSmartPointer<vtkMapper> mapper;
            if (polyDataMapper) mapper = vtkSmartPointer<vtkPolyDataMapper>::New();
            else mapper = vtkSmartPointer<vtkDataSetMapper>::New();
            mapper->SetInputDataObject(output);
            mapper->SetScalarVisibility(source->GetMapper()->GetScalarVisibility());
            vtkSmartPointer<vtkActor> actor = vtkSmartPointer<vtkActor>::New();
            actor->SetMapper(mapper);
            actor->GetProperty()->DeepCopy(source->GetProperty());
            actor->SetVisibility(source->GetVisibility());
            actor->PickableOff();
            return actor;
        }
    }

    void PartActor::RefreshAnimatedCopy(PartActor& source)
    {
        // Translation does not rotate normals. Share the immutable source normals for this frame.
        vtkMatrix4x4* matrix = CopyTransform->GetMatrix();
        bool translation = true;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                if (matrix->GetElement(i, j) != (i == j ? 1.0 : 0.0)) translation = false;
        // Connectivity (including the reversed winding of a mirror) stays with the copy.
        auto update = [&](vtkActor* from, vtkActor* to)
        {
            if (!from || !to) return;
            auto* input = vtkPolyData::SafeDownCast(from->GetMapper()->GetInput());
            auto* output = vtkPolyData::SafeDownCast(to->GetMapper()->GetInput());
            if (!input || !output || !input->GetPoints() || !output->GetPoints()) return;
            vtkPoints* points = output->GetPoints();
            if (from == source.ElementEdges && input->GetPoints() == source.GetPolyData()->GetPoints())
                output->SetPoints(GetPolyData()->GetPoints());
            else
            {
                if (from == source.ElementEdges && points == GetPolyData()->GetPoints())
                {
                    vtkNew<vtkPoints> separate;
                    separate->SetDataType(points->GetDataType());
                    output->SetPoints(separate);
                    points = separate;
                }
                if (translation && input->GetPoints()->GetDataType() == VTK_FLOAT && points->GetDataType() == VTK_FLOAT)
                {
                    points->SetNumberOfPoints(input->GetNumberOfPoints());
                    const float* xyz = static_cast<const float*>(input->GetPoints()->GetVoidPointer(0));
                    float* result = static_cast<float*>(points->GetVoidPointer(0));
                    double x = matrix->GetElement(0, 3), y = matrix->GetElement(1, 3), z = matrix->GetElement(2, 3);
                    vtkIdType length = 3 * input->GetNumberOfPoints();
                    vtkIdType i = 0;
                    // Four packed points span three SIMD registers. Keep double addition for offsets
                    // that cannot be represented exactly in the point precision.
                    float dx = static_cast<float>(x), dy = static_cast<float>(y), dz = static_cast<float>(z);
                    if (dx == x && dy == y && dz == z)
                    {
                        const __m128 a = _mm_setr_ps(dx, dy, dz, dx);
                        const __m128 b = _mm_setr_ps(dy, dz, dx, dy);
                        const __m128 c = _mm_setr_ps(dz, dx, dy, dz);
                        for (; i + 12 <= length; i += 12)
                        {
                            _mm_storeu_ps(result + i, _mm_add_ps(_mm_loadu_ps(xyz + i), a));
                            _mm_storeu_ps(result + i + 4, _mm_add_ps(_mm_loadu_ps(xyz + i + 4), b));
                            _mm_storeu_ps(result + i + 8, _mm_add_ps(_mm_loadu_ps(xyz + i + 8), c));
                        }
                    }
                    for (; i < length; i += 3)
                    {
                        result[i] = static_cast<float>(xyz[i] + x);
                        result[i + 1] = static_cast<float>(xyz[i + 1] + y);
                        result[i + 2] = static_cast<float>(xyz[i + 2] + z);
                    }
                }
                else
                {
                    points->Reset();
                    CopyTransform->TransformPoints(input->GetPoints(), points);
                }
                points->Modified();
            }
            vtkDataArray* normals = input->GetPointData()->GetNormals();
            vtkDataArray* target = output->GetPointData()->GetNormals();
            if (translation && target && normals) output->GetPointData()->SetNormals(normals);
            else if (normals && target)
            {
                target->Reset();
                CopyTransform->TransformNormals(normals, target);
                target->Modified();
            }
        };
        update(source.Geometry, Geometry);
        update(source.ElementEdges, ElementEdges);
        update(source.ModelEdges, ModelEdges);
        Extremes = source.Extremes;
        HasExtremeNodes = source.HasExtremeNodes;
        if (source.PointScalars)
        {
            // Directional overrides replace the copy's array in SetPointScalars, leaving the source intact.
            PointScalars = source.PointScalars;
            GetPolyData()->GetPointData()->SetScalars(PointScalars);
        }
    }

    PartActor::PartActor(PartActor& source, vtkTransform* transform)
        : Style(source.Style), ParentName(source.ParentName), SourceCells(source.SourceCells),
          ColorTable(source.ColorTable), Extremes(source.Extremes), HasExtremeNodes(source.HasExtremeNodes),
          HatchIndex(source.HatchIndex), HasVolumeCells(source.HasVolumeCells)
    {
        std::copy(source.SectionColor, source.SectionColor + 4, SectionColor);
        CopyTransform = transform;
        bool polyDataMapper = vtkPolyDataMapper::SafeDownCast(source.Geometry->GetMapper()) != nullptr;
        Geometry = TransformActor(source.Geometry, transform, polyDataMapper);
        UseInfiniteViewer(Geometry);
        // ActiViz never picks a copy (checked by selection_s4)
        Style.pickable = 0;
        if (source.ElementEdges != nullptr) ElementEdges = TransformActor(source.ElementEdges, transform, false);
        if (source.ModelEdges != nullptr) ModelEdges = TransformActor(source.ModelEdges, transform, false);
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        if (source.PointScalars != nullptr && polyData != nullptr)
            PointScalars = vtkFloatArray::SafeDownCast(polyData->GetPointData()->GetArray("scalars"));
        if (source.GetVolumeGrid() != nullptr)
        {
            vtkNew<vtkTransformFilter> gridTransform;
            gridTransform->SetInputData(source.VolumeGrid);
            gridTransform->SetTransform(transform);
            gridTransform->Update();
            VolumeGrid = vtkUnstructuredGrid::SafeDownCast(gridTransform->GetOutput());
        }
        UpdateColor();
    }

    namespace
    {
        // VTK normally walks the cell connectivity for rendering bounds. For a surface using every
        // point the point bounds are identical, including on an interpolated frame.
        class AnimationMapper final : public vtkOpenGLPolyDataMapper
        {
        public:
            static AnimationMapper* New();
            vtkTypeMacro(AnimationMapper, vtkOpenGLPolyDataMapper);
            void CheckCoverage(vtkPolyData* data, const std::vector<std::array<int, 3>>& triangles)
            {
                Covered = nullptr;
                if (triangles.empty()) return;
                std::vector<unsigned char> used(static_cast<size_t>(data->GetNumberOfPoints()));
                for (const auto& triangle : triangles)
                    for (int id : triangle) used[id] = 1;
                if (std::find(used.begin(), used.end(), 0) != used.end()) return;
                Covered = data->GetPolys();
                CheckedTime = Covered->GetMTime();
                Count = data->GetNumberOfPoints();
            }

            void SetEndpoints(vtkPoints* first, vtkPoints* second, double weight,
                              vtkDataArray* normals = nullptr, vtkDataArray* nextNormals = nullptr,
                              vtkFloatArray* values = nullptr, vtkFloatArray* nextValues = nullptr)
            {
                // A single subframe is cheaper to upload directly. Repeated subframes reuse both endpoint VBOs.
                bool interpolate = first && second && first == First && second == Second &&
                                   (Interpolate || (CanDrawUnshifted(first) && CanDrawUnshifted(second)));
                First = first;
                Second = second;
                Weight = static_cast<float>(weight);
                Complement = static_cast<float>(1 - weight);
                if (interpolate == Interpolate) return;
                Interpolate = interpolate;
                NextAttribute = nullptr;
                if (NextNormals) RemoveVertexAttributeMapping("pmxNextNormal");
                if (NextColor) RemoveVertexAttributeMapping("pmxNextColor");
                FirstNormals = nullptr;
                NextNormals = nullptr;
                FirstValues = nullptr;
                NextColor = nullptr;
                ColorTable = nullptr;
                if (Interpolate)
                {
                    PreviousShiftMethod = GetVBOShiftScaleMethod();
                    SetVBOShiftScaleMethod(vtkPolyDataMapper::DISABLE_SHIFT_SCALE);
                    NextAttribute = vtkSmartPointer<vtkFloatArray>::New();
                    NextAttribute->ShallowCopy(Second->GetData());
                    NextAttribute->SetName("pmxNextPoint");
                    MapDataArrayToVertexAttribute("pmxNextMC", "pmxNextPoint", vtkDataObject::FIELD_ASSOCIATION_POINTS, -1);
                    if (normals && nextNormals && nextNormals->GetDataType() == VTK_FLOAT)
                    {
                        FirstNormals = normals;
                        NextNormals = vtkSmartPointer<vtkFloatArray>::New();
                        NextNormals->ShallowCopy(nextNormals);
                        NextNormals->SetName("pmxNextNormal");
                        MapDataArrayToVertexAttribute("pmxNextNormal", "pmxNextNormal", vtkDataObject::FIELD_ASSOCIATION_POINTS, -1);
                    }
                    PrepareColorInterpolation(values, nextValues);
                }
                else
                {
                    RemoveVertexAttributeMapping("pmxNextMC");
                    SetVBOShiftScaleMethod(PreviousShiftMethod);
                }
                Modified();
            }

        protected:
            void BuildBufferObjects(vtkRenderer* renderer, vtkActor* actor) override
            {
                // Only substitute the draw input. Locators, sections, transformations and bounds read the CPU frame.
                if (Interpolate && CurrentInput && First && Second)
                {
                    if (NextColor && (!GetScalarVisibility() || !GetInterpolateScalarsBeforeMapping() ||
                                      !CurrentInput->GetPointData()->GetScalars() || GetLookupTable() != ColorTable ||
                                      ColorTable->GetMTime() != ColorTime))
                    {
                        SetEndpoints(nullptr, nullptr, 0);
                        Superclass::BuildBufferObjects(renderer, actor);
                        return;
                    }
                    vtkNew<vtkPolyData> draw;
                    draw->ShallowCopy(CurrentInput);
                    draw->SetPoints(First);
                    draw->GetPointData()->AddArray(NextAttribute);
                    if (NextNormals)
                    {
                        draw->GetPointData()->SetNormals(FirstNormals);
                        draw->GetPointData()->AddArray(NextNormals);
                    }
                    if (NextColor)
                    {
                        draw->GetPointData()->SetScalars(FirstValues);
                        draw->GetPointData()->AddArray(NextColor);
                    }
                    vtkPolyData* original = CurrentInput;
                    CurrentInput = draw;
                    Superclass::BuildBufferObjects(renderer, actor);
                    CurrentInput = original;
                    vtkOpenGLVertexBufferObject* positions = VBOs->GetVBO("vertexMC");
                    // Shifted VBOs and special render passes need VTK's own coordinate conversion.
                    if (positions && !positions->GetCoordShiftAndScaleEnabled() &&
                        VBOs->GetNumberOfTuples("pmxNextMC") == First->GetNumberOfPoints()) return;
                    SetEndpoints(nullptr, nullptr, 0);
                }
                Superclass::BuildBufferObjects(renderer, actor);
            }

            void ReplaceShaderValues(std::map<vtkShader::Type, vtkShader*> shaders, vtkRenderer* renderer,
                                     vtkActor* actor) override
            {
                Superclass::ReplaceShaderValues(shaders, renderer, actor);
                if (!Interpolate) return;
                vtkShader* vertex = shaders.at(vtkShader::Vertex);
                std::string source = vertex->GetSource();
                size_t main = source.find("void main");
                size_t body = source.find('{', main);
                if (body == std::string::npos) return;
                std::string code = source.substr(body + 1);
                vtkShaderProgram::Substitute(code, "vertexMC", "pmxPosition");
                std::string attributes = "in vec3 pmxNextMC;\nuniform vec2 pmxWeights;\n";
                std::string setup;
                if (NextNormals && source.find("in vec3 normalMC;") != std::string::npos)
                {
                    attributes += "in vec3 pmxNextNormal;\n";
                    setup = "vec3 pmxN = pmxWeights.x * normalMC + pmxWeights.y * pmxNextNormal;\n"
                            "if (dot(pmxN, pmxN) > 0.0) pmxN = normalize(pmxN);\n";
                    vtkShaderProgram::Substitute(code, "normalMC", "pmxN");
                }
                if (NextColor && source.find("in vec2 colorTCoord;") != std::string::npos)
                {
                    attributes += "in vec2 pmxNextColor;\n";
                    vtkShaderProgram::Substitute(code, "= colorTCoord;",
                                                 "= pmxWeights.x * colorTCoord + pmxWeights.y * pmxNextColor;");
                }
                vertex->SetSource(source.substr(0, main) + attributes +
                    source.substr(main, body - main + 1) +
                    "\nvec4 pmxPosition = vec4(pmxWeights.x * vertexMC.xyz + pmxWeights.y * pmxNextMC, 1.0);\n" + setup + code);
            }

            void SetMapperShaderParameters(vtkOpenGLHelper& cell, vtkRenderer* renderer, vtkActor* actor) override
            {
                Superclass::SetMapperShaderParameters(cell, renderer, actor);
                if (Interpolate && cell.Program->IsUniformUsed("pmxWeights"))
                {
                    float weights[2] = { Complement, Weight };
                    cell.Program->SetUniform2f("pmxWeights", weights);
                }
            }

            void ComputeBounds() override
            {
                vtkPolyData* data = GetInput();
                if (Covered && data && data->GetPolys() == Covered && CheckedTime == Covered->GetMTime() &&
                    data->GetNumberOfPoints() == Count)
                    data->GetPoints()->GetBounds(Bounds);
                else Superclass::ComputeBounds();
            }

        private:
            // With a fixed linear lookup table, VTK's texture coordinates are affine in the scalar.
            // Use VTK itself for the endpoint mapping, including its half-texel offset.
            void PrepareColorInterpolation(vtkFloatArray* values, vtkFloatArray* next)
            {
                auto* table = vtkLookupTable::SafeDownCast(GetLookupTable());
                if (!values || !next || !GetScalarVisibility() || !GetInterpolateScalarsBeforeMapping() ||
                    !table || table->UsingLogScale() || table->GetIndexedLookup() ||
                    values->GetNumberOfTuples() != First->GetNumberOfPoints() ||
                    next->GetNumberOfTuples() != First->GetNumberOfPoints()) return;
                double* range = GetScalarRange();
                if (range[0] >= range[1]) return;
                for (auto* array : { values, next })
                {
                    const float* p = array->GetPointer(0);
                    for (vtkIdType i = 0; i < array->GetNumberOfValues(); i++)
                        if (!(p[i] >= range[0] && p[i] <= range[1])) return;
                }
                vtkNew<vtkPolyData> endpoint;
                endpoint->SetPoints(Second);
                endpoint->GetPointData()->SetScalars(next);
                vtkNew<vtkPolyDataMapper> mapper;
                mapper->SetInputData(endpoint);
                mapper->SetLookupTable(table);
                mapper->SetScalarRange(range);
                mapper->InterpolateScalarsBeforeMappingOn();
                mapper->MapScalars(endpoint, 1.0);
                if (!mapper->GetColorCoordinates()) return;
                NextColor = mapper->GetColorCoordinates();
                NextColor->SetName("pmxNextColor");
                FirstValues = values;
                ColorTable = table;
                ColorTime = table->GetMTime();
                MapDataArrayToVertexAttribute("pmxNextColor", "pmxNextColor", vtkDataObject::FIELD_ASSOCIATION_POINTS, -1);
            }

            vtkSmartPointer<vtkDataArray> FirstNormals;
            vtkSmartPointer<vtkFloatArray> NextNormals;
            vtkSmartPointer<vtkFloatArray> FirstValues;
            vtkSmartPointer<vtkFloatArray> NextColor;
            vtkSmartPointer<vtkLookupTable> ColorTable;
            vtkMTimeType ColorTime = 0;

            static bool CanDrawUnshifted(vtkPoints* points)
            {
                // Keep VTK's shifted coordinates for small features far from the origin.
                const double* bounds = points->GetBounds();
                double extent = 0;
                double magnitude = 0;
                for (int i = 0; i < 6; i += 2)
                {
                    extent = std::max(extent, bounds[i + 1] - bounds[i]);
                    magnitude = std::max(magnitude, std::max(std::abs(bounds[i]), std::abs(bounds[i + 1])));
                }
                return extent > 0 && magnitude < extent * 64;
            }

            int PreviousShiftMethod = vtkPolyDataMapper::AUTO_SHIFT_SCALE;
            vtkSmartPointer<vtkPoints> First;
            vtkSmartPointer<vtkPoints> Second;
            bool Interpolate = false;
            float Weight = 0;
            float Complement = 1;
            vtkSmartPointer<vtkFloatArray> NextAttribute;
            vtkSmartPointer<vtkCellArray> Covered;
            vtkMTimeType CheckedTime = 0;
            vtkIdType Count = 0;
        };

        vtkStandardNewMacro(AnimationMapper);

        vtkSmartPointer<vtkPoints> CreateFloatPoints(const float* coordinates, int count, vtkPoints* previous)
        {
            if (coordinates == nullptr) return nullptr;
            if (previous && previous->GetReferenceCount() == 1 && previous->GetNumberOfPoints() == count)
            {
                std::memcpy(previous->GetVoidPointer(0), coordinates, sizeof(float) * 3 * static_cast<size_t>(count));
                previous->Modified();
                return previous;
            }
            vtkNew<vtkFloatArray> data;
            data->SetNumberOfComponents(3);
            data->SetNumberOfTuples(count);
            std::memcpy(data->GetPointer(0), coordinates, sizeof(float) * 3 * static_cast<size_t>(count));
            vtkSmartPointer<vtkPoints> points = vtkSmartPointer<vtkPoints>::New();
            points->SetData(data);
            return points;
        }

        // The values of two arrays of the same shape weighted toward the second; written into the reused array when
        // it has that shape
        vtkSmartPointer<vtkFloatArray> BlendArrays(vtkDataArray* first, vtkDataArray* second, double weight,
                                                   vtkFloatArray* reused)
        {
            if (first == nullptr || second == nullptr) return nullptr;
            int components = first->GetNumberOfComponents();
            vtkIdType tuples = first->GetNumberOfTuples();
            if (second->GetNumberOfComponents() != components || second->GetNumberOfTuples() != tuples) return nullptr;
            vtkSmartPointer<vtkFloatArray> blended = reused;
            if (blended == nullptr || blended->GetNumberOfComponents() != components ||
                blended->GetNumberOfTuples() != tuples)
            {
                blended = vtkSmartPointer<vtkFloatArray>::New();
                blended->SetNumberOfComponents(components);
                blended->SetNumberOfTuples(tuples);
            }
            float* target = blended->GetPointer(0);
            vtkIdType count = tuples * components;
            vtkFloatArray* firstFloats = vtkFloatArray::SafeDownCast(first);
            vtkFloatArray* secondFloats = vtkFloatArray::SafeDownCast(second);
            if (firstFloats != nullptr && secondFloats != nullptr)
            {
                const float* firstValues = firstFloats->GetPointer(0);
                const float* secondValues = secondFloats->GetPointer(0);
                float firstWeight = static_cast<float>(1 - weight);
                float secondWeight = static_cast<float>(weight);
                // The native renderer is x64. Keep the two rounded products separate, as in the scalar tail.
                const __m128 left = _mm_set1_ps(firstWeight);
                const __m128 right = _mm_set1_ps(secondWeight);
                vtkIdType i = 0;
                for (; i + 4 <= count; i += 4)
                {
                    __m128 a = _mm_mul_ps(left, _mm_loadu_ps(firstValues + i));
                    __m128 b = _mm_mul_ps(right, _mm_loadu_ps(secondValues + i));
                    _mm_storeu_ps(target + i, _mm_add_ps(a, b));
                }
                for (; i < count; i++) target[i] = firstWeight * firstValues[i] + secondWeight * secondValues[i];
            }
            else
            {
                for (vtkIdType i = 0; i < count; i++)
                {
                    vtkIdType tuple = i / components;
                    int component = static_cast<int>(i % components);
                    target[i] = static_cast<float>((1 - weight) * first->GetComponent(tuple, component) +
                                                   weight * second->GetComponent(tuple, component));
                }
            }
            blended->Modified();
            return blended;
        }

        vtkSmartPointer<vtkPoints> BlendPoints(vtkPoints* first, vtkPoints* second, double weight, vtkPoints* reused)
        {
            if (first == nullptr || second == nullptr) return nullptr;
            vtkFloatArray* reusedData = reused != nullptr ? vtkFloatArray::SafeDownCast(reused->GetData()) : nullptr;
            vtkSmartPointer<vtkFloatArray> data = BlendArrays(first->GetData(), second->GetData(), weight, reusedData);
            if (data == nullptr) return nullptr;
            if (reused != nullptr && data.GetPointer() == reusedData)
            {
                reused->Modified();
                return reused;
            }
            vtkSmartPointer<vtkPoints> points = vtkSmartPointer<vtkPoints>::New();
            points->SetData(data);
            return points;
        }

        void NormalizeVectors(vtkFloatArray* vectors)
        {
            if (vectors == nullptr || vectors->GetNumberOfComponents() != 3) return;
            float* values = vectors->GetPointer(0);
            vtkIdType count = vectors->GetNumberOfTuples();
            vtkIdType i = 0;
            // Each unaligned load spans one extra float. Leave at least one full vector for the scalar tail.
            for (; i + 4 < count; i += 4)
            {
                float* row = values + 3 * i;
                __m128 x = _mm_loadu_ps(row);
                __m128 y = _mm_loadu_ps(row + 3);
                __m128 z = _mm_loadu_ps(row + 6);
                __m128 extra = _mm_loadu_ps(row + 9);
                _MM_TRANSPOSE4_PS(x, y, z, extra);
                __m128 length = _mm_sqrt_ps(_mm_add_ps(_mm_add_ps(_mm_mul_ps(x, x), _mm_mul_ps(y, y)), _mm_mul_ps(z, z)));
                length = _mm_or_ps(length, _mm_and_ps(_mm_cmpeq_ps(length, _mm_setzero_ps()), _mm_set1_ps(1.0f)));
                x = _mm_div_ps(x, length);
                y = _mm_div_ps(y, length);
                z = _mm_div_ps(z, length);
                _MM_TRANSPOSE4_PS(x, y, z, extra);
                _mm_storeu_ps(row, x);
                _mm_storeu_ps(row + 3, y);
                _mm_storeu_ps(row + 6, z);
                _mm_storeu_ps(row + 9, extra);
            }
            for (; i < count; i++)
            {
                float* vector = values + 3 * i;
                float length = std::sqrt(vector[0] * vector[0] + vector[1] * vector[1] + vector[2] * vector[2]);
                if (length <= 0) continue;
                vector[0] /= length;
                vector[1] /= length;
                vector[2] /= length;
            }
        }
    }

    // Port of the frame part of InitializeAnimation: the frame's points, with the normals of the surface at them,
    // its values and extreme nodes. The normals are computed as those of the drawn surface (CreateFromMesh), since
    // the ambient occlusion samples around them and the last frame must shade as the plot it replaces
    void PartActor::AddAnimationFrame(const float* coordinates, int pointCount, const float* values, int valueCount,
                                      const vtkn_extreme_nodes* extremes, const float* modelEdgeCoordinates,
                                      int modelEdgePointCount, int slot, int number)
    {
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        Require(polyData != nullptr, "The actor has no points to animate.");
        Require(coordinates == nullptr || pointCount == polyData->GetNumberOfPoints(),
                "There must be one frame point per point of the actor.");
        AnimationFrame frame;
        // A displayed frame or a shader endpoint can outlive its slot. Only recycle exclusive buffers.
        AnimationFrame* old = slot >= 0 && slot < static_cast<int>(AnimationFrames.size()) ? &AnimationFrames[slot] : nullptr;
        frame.Points = CreateFloatPoints(coordinates, pointCount, old ? old->Points.GetPointer() : nullptr);
        frame.ModelEdgesPoints = CreateFloatPoints(modelEdgeCoordinates, modelEdgePointCount,
                                                   old ? old->ModelEdgesPoints.GetPointer() : nullptr);
        if (values != nullptr)
        {
            if (old && old->Values && old->Values->GetReferenceCount() == 1) frame.Values = old->Values;
            else frame.Values = vtkSmartPointer<vtkFloatArray>::New();
            frame.Values->SetName("scalars");
            frame.Values->SetNumberOfValues(valueCount);
            std::copy_n(values, valueCount, frame.Values->GetPointer(0));
            frame.Values->Modified();
        }
        if (extremes != nullptr)
        {
            frame.HasExtremes = true;
            frame.Extremes = *extremes;
        }
        if (AnimationFrames.empty()) AnimationSmooth = polyData->GetPointData()->GetNormals() != nullptr;
        bool first = AnimationFrames.empty();
        if (slot < 0) slot = static_cast<int>(AnimationFrames.size());
        if (slot > static_cast<int>(AnimationFrames.size()))
            throw Error(VTKN_ERROR_INVALID_ARGUMENT, "Animation cache slots must be filled in order.");
        frame.Number = number < 0 ? slot : number;
        if (old && frame.Points && old->PointNormals && old->PointNormals->GetReferenceCount() == 1 &&
            !AnimationTriangles.empty())
        {
            frame.PointNormals = old->PointNormals;
            PrepareNormals(frame, polyData);
        }
        if (slot == static_cast<int>(AnimationFrames.size())) AnimationFrames.push_back(std::move(frame));
        else AnimationFrames[slot] = std::move(frame);
        if (first) SetAnimationFrame(AnimationFrames.front().Number);
    }

    void PartActor::EnsureNormals(AnimationFrame& frame, int keep)
    {
        if (!AnimationSmooth || !frame.Points || frame.PointNormals) return;
        // Track slots because streamed frames can have arbitrary frame numbers.
        int slot = static_cast<int>(&frame - AnimationFrames.data());
        auto current = std::find(NormalCache.begin(), NormalCache.end(), slot);
        if (current != NormalCache.end()) std::rotate(current, current + 1, NormalCache.end());
        else
        {
            if (NormalCache.front() >= 0 && AnimationFrames[NormalCache.front()].Number == keep)
                std::rotate(NormalCache.begin(), NormalCache.begin() + 1, NormalCache.end());
            if (NormalCache.front() >= 0) AnimationFrames[NormalCache.front()].PointNormals = nullptr;
            std::rotate(NormalCache.begin(), NormalCache.begin() + 1, NormalCache.end());
            NormalCache.back() = slot;
        }
        PrepareNormals(frame, vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput()));
    }

    void PartActor::PrepareNormals(AnimationFrame& frame, vtkPolyData* polyData)
    {
        vtkCellArray* polys = polyData->GetPolys();
        if (AnimationPolys != polys || AnimationPolysTime != polys->GetMTime())
        {
            AnimationPolys = polys;
            AnimationPolysTime = polys->GetMTime();
            AnimationOriented = AreTrianglesOrientedConsistently(polyData);
            AnimationTriangles.clear();
            if (AnimationOriented && polys->GetNumberOfCells() > 0 &&
                polyData->GetNumberOfCells() == polys->GetNumberOfCells())
            {
                AnimationTriangles.reserve(static_cast<size_t>(polys->GetNumberOfCells()));
                vtkNew<vtkIdList> storage;
                for (vtkIdType i = 0; i < polys->GetNumberOfCells(); i++)
                {
                    vtkIdType size;
                    const vtkIdType* ids;
                    polys->GetCellAtId(i, size, ids, storage);
                    AnimationTriangles.push_back({ static_cast<int>(ids[0]), static_cast<int>(ids[1]),
                                                   static_cast<int>(ids[2]) });
                }
            }
            if (auto* mapper = AnimationMapper::SafeDownCast(Geometry->GetMapper()))
                mapper->CheckCoverage(polyData, AnimationTriangles);
        }
        if (!AnimationTriangles.empty() && !polyData->GetCellData()->GetNormals())
        {
            // Add unit cell normals in connectivity order, preserving VTK's equal weighting and zero normals.
            vtkSmartPointer<vtkFloatArray> normals = vtkFloatArray::SafeDownCast(frame.PointNormals);
            if (!normals) normals = vtkSmartPointer<vtkFloatArray>::New();
            normals->SetNumberOfComponents(3);
            normals->SetNumberOfTuples(frame.Points->GetNumberOfPoints());
            float* sums = normals->GetPointer(0);
            std::fill_n(sums, normals->GetNumberOfValues(), 0.0f);
            const float* xyz = static_cast<const float*>(frame.Points->GetData()->GetVoidPointer(0));
            for (const auto& triangle : AnimationTriangles)
            {
                AccumulateNormal(xyz, triangle, sums);
            }
            NormalizeNormals(normals);
            normals->Modified();
            frame.PointNormals = normals;
        }
        else
        {
            vtkNew<vtkPolyData> framePolyData;
            framePolyData->ShallowCopy(polyData);
            framePolyData->SetPoints(frame.Points);
            framePolyData->GetPointData()->SetNormals(nullptr);
            frame.PointNormals = ComputePointNormals(framePolyData, &AnimationOriented);
        }
        if (frame.PointNormals != nullptr) frame.PointNormals->SetName(PointNormalsName);
    }

    PartActor::AnimationFrame& PartActor::FindFrame(int number)
    {
        if (number >= 0 && number < static_cast<int>(AnimationFrames.size()) && AnimationFrames[number].Number == number)
            return AnimationFrames[number];
        for (auto& frame : AnimationFrames)
            if (frame.Number == number) return frame;
        throw Error(VTKN_ERROR_INVALID_ARGUMENT, "The animation frame cannot be set.");
    }

    // Port of vtkMaxActor.SetAnimationFrame without the volume grid of the frame
    void PartActor::SetAnimationFrame(int frameNumber)
    {
        AnimationFrame& frame = FindFrame(frameNumber);
        EnsureNormals(frame, -1);
        if (auto* mapper = AnimationMapper::SafeDownCast(Geometry->GetMapper()))
            mapper->SetEndpoints(nullptr, nullptr, 0);
        ApplyAnimationFrame(frame);
    }

    // The points, normals and values of the frame between two frames are blended linearly into buffers kept for the
    // next blended frame; the extreme nodes are the nearer frame's with the blended extreme values
    void PartActor::SetAnimationFrame(int frameNumber, int nextFrameNumber, double weight)
    {
        if (weight <= 0 || nextFrameNumber == frameNumber)
        {
            SetAnimationFrame(frameNumber);
            return;
        }
        AnimationFrame& first = FindFrame(frameNumber);
        AnimationFrame& second = FindFrame(nextFrameNumber);
        if (weight >= 1)
        {
            SetAnimationFrame(nextFrameNumber);
            return;
        }
        EnsureNormals(first, nextFrameNumber);
        EnsureNormals(second, frameNumber);
        AnimationFrame& blended = BlendedAnimationFrame;
        blended.Points = BlendPoints(first.Points, second.Points, weight, blended.Points);
        blended.ModelEdgesPoints = BlendPoints(first.ModelEdgesPoints, second.ModelEdgesPoints, weight,
                                               blended.ModelEdgesPoints);
        vtkSmartPointer<vtkFloatArray> normals =
            BlendArrays(first.PointNormals, second.PointNormals, weight, vtkFloatArray::SafeDownCast(blended.PointNormals));
        NormalizeVectors(normals);
        if (normals != nullptr) normals->SetName(PointNormalsName);
        blended.PointNormals = normals;
        blended.Values = BlendArrays(first.Values, second.Values, weight, blended.Values);
        if (blended.Values != nullptr) blended.Values->SetName("scalars");
        blended.HasExtremes = first.HasExtremes && second.HasExtremes;
        if (blended.HasExtremes)
        {
            blended.Extremes = weight < 0.5 ? first.Extremes : second.Extremes;
            blended.Extremes.min_value = (1 - weight) * first.Extremes.min_value + weight * second.Extremes.min_value;
            blended.Extremes.max_value = (1 - weight) * first.Extremes.max_value + weight * second.Extremes.max_value;
        }
        if (auto* mapper = AnimationMapper::SafeDownCast(Geometry->GetMapper()))
            mapper->SetEndpoints(first.Points, second.Points, weight, first.PointNormals, second.PointNormals,
                                 first.Values, second.Values);
        ApplyAnimationFrame(blended);
    }

    void PartActor::ApplyAnimationFrame(const AnimationFrame& frame)
    {
        // VTK 9 computes the bounds of a data set again only when its points changed after the last computation;
        // the points of a frame are older, so they are marked modified when they are shown
        if (frame.Points != nullptr) frame.Points->Modified();
        if (frame.ModelEdgesPoints != nullptr) frame.ModelEdgesPoints->Modified();
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        if (frame.Points != nullptr)
        {
            polyData->SetPoints(frame.Points);
            if (ElementEdges != nullptr)
            {
                vtkPolyData* edges = vtkPolyData::SafeDownCast(ElementEdges->GetMapper()->GetInput());
                if (edges != nullptr && edges->GetNumberOfPoints() == frame.Points->GetNumberOfPoints())
                    edges->SetPoints(frame.Points);
            }
            polyData->GetPointData()->SetNormals(frame.PointNormals);
        }
        if (frame.ModelEdgesPoints != nullptr && ModelEdges != nullptr)
        {
            vtkPolyData* modelEdges = vtkPolyData::SafeDownCast(ModelEdges->GetMapper()->GetInput());
            if (modelEdges != nullptr) modelEdges->SetPoints(frame.ModelEdgesPoints);
        }
        if (frame.Values != nullptr)
        {
            polyData->GetPointData()->SetScalars(frame.Values);
            PointScalars = frame.Values;
        }
        if (frame.HasExtremes)
        {
            Extremes = frame.Extremes;
            HasExtremeNodes = true;
        }
        if (CellLocator != nullptr) CellLocator->Modified();
    }

    namespace
    {
        void CopyPointCoordinates(vtkPoints* points, const double* coordinates, int count)
        {
            if (count == 0) return;
            if (auto* values = vtkDoubleArray::SafeDownCast(points->GetData()))
                std::memcpy(values->GetPointer(0), coordinates, sizeof(double) * 3 * static_cast<size_t>(count));
            else
                for (int i = 0; i < count; i++) points->SetPoint(i, coordinates + 3LL * i);
            points->Modified();
        }
    }

    void PartActor::SetPoints(const double* coordinates, int count, const double* normals)
    {
        vtkPolyData* polyData = SymbolInput != nullptr ? SymbolInput.GetPointer()
                                                       : vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        Require(polyData != nullptr && polyData->GetPoints() != nullptr, "The actor has no points to move.");
        Require(count == polyData->GetNumberOfPoints(), "There must be one coordinate per point of the actor.");
        Require(count == 0 || coordinates != nullptr, "The coordinates must not be null.");
        vtkPoints* points = polyData->GetPoints();
        CopyPointCoordinates(points, coordinates, count);
        vtkDataArray* pointNormals = polyData->GetPointData()->GetNormals();
        if (normals != nullptr && pointNormals != nullptr && pointNormals->GetNumberOfTuples() == count)
        {
            for (int i = 0; i < count; i++) pointNormals->SetTuple(i, normals + 3 * i);
            pointNormals->Modified();
        }
        polyData->Modified();
        if (CellLocator != nullptr) CellLocator->Modified();
    }

    void PartActor::SetPartPoints(const double* coordinates, int count, const double* edgeCoordinates, int edgeCount,
                                  bool deform)
    {
        Require(ModelEdgesForHighlight == nullptr && !IsAnimated(), "Expected a part with ordinary model edges.");
        vtkPolyData* edges = GetModelEdgesForHighlight();
        Require(edgeCount == (edges == nullptr ? 0 : edges->GetNumberOfPoints()), "Unexpected model edge point count.");
        Require(edgeCount == 0 || edgeCoordinates != nullptr, "Missing model edge coordinates.");
        // The source key describes the original coordinates and must no longer match a later redraw.
        Source = { { 0, 0 } };
        VolumeGrid = nullptr;
        SourceVolume = nullptr;
        SetPoints(coordinates, count, nullptr);
        if (deform)
        {
            vtkPolyData* surface = GetPolyData();
            surface->GetPointData()->SetNormals(nullptr);
            auto normals = ComputePointNormals(surface, &AnimationOriented);
            if (normals) normals->SetName(PointNormalsName);
            surface->GetPointData()->SetNormals(normals);
        }
        if (edgeCount > 0)
        {
            vtkPoints* points = edges->GetPoints();
            CopyPointCoordinates(points, edgeCoordinates, edgeCount);
        }
    }

    void PartActor::SetPosition(const double position[3])
    {
        Geometry->SetPosition(position[0], position[1], position[2]);
        if (ModelEdges != nullptr) ModelEdges->SetPosition(position[0], position[1], position[2]);
        if (ElementEdges != nullptr) ElementEdges->SetPosition(position[0], position[1], position[2]);
    }

    vtkSmartPointer<vtkUnstructuredGrid> BuildUnstructuredGrid(const vtkn_mesh& mesh)
    {
        CheckMesh(mesh, "volume grid");
        vtkNew<vtkDoubleArray> coordinates;
        coordinates->SetNumberOfComponents(3);
        coordinates->SetNumberOfTuples(mesh.point_count);
        if (mesh.point_count > 0)
            std::memcpy(coordinates->GetPointer(0), mesh.coordinates, sizeof(double) * 3 * static_cast<size_t>(mesh.point_count));
        vtkNew<vtkPoints> points;
        points->SetData(coordinates);
        vtkNew<vtkCellArray> cells;
        vtkNew<vtkUnsignedCharArray> types;
        const int32_t* cell = mesh.cells;
        for (int i = 0; i < mesh.cell_count; i++)
        {
            std::vector<vtkIdType> ids(cell + 1, cell + 1 + cell[0]);
            cells->InsertNextCell(static_cast<vtkIdType>(ids.size()), ids.data());
            types->InsertNextValue(mesh.cell_types[i]);
            cell += cell[0] + 1;
        }
        vtkSmartPointer<vtkUnstructuredGrid> grid = vtkSmartPointer<vtkUnstructuredGrid>::New();
        grid->SetPoints(points);
        grid->SetCells(types, cells);
        // The ids of the element-wise section travel through its filters as plain arrays, as AddSectionViewIdArrays
        if (mesh.point_ids != nullptr)
        {
            vtkSmartPointer<vtkIdTypeArray> nodeIds = ToIdArray(std::vector<int>(mesh.point_ids,
                                                                                 mesh.point_ids + mesh.point_count));
            nodeIds->SetName(SectionViewNodeIdsName);
            grid->GetPointData()->AddArray(nodeIds);
        }
        if (mesh.cell_ids != nullptr)
        {
            vtkSmartPointer<vtkIdTypeArray> elementIds = ToIdArray(std::vector<int>(mesh.cell_ids,
                                                                                    mesh.cell_ids + mesh.cell_count));
            elementIds->SetName(SectionViewElementIdsName);
            grid->GetCellData()->AddArray(elementIds);
        }
        return grid;
    }

    void PartActor::AddClippingPlane(vtkPlane* plane)
    {
        Geometry->GetMapper()->AddClippingPlane(plane);
        if (ElementEdges != nullptr) ElementEdges->GetMapper()->AddClippingPlane(plane);
        if (ModelEdges != nullptr) ModelEdges->GetMapper()->AddClippingPlane(plane);
        if (Style.representation == VTKN_REPRESENTATION_SOLID_AS_SHELL) Geometry->GetProperty()->BackfaceCullingOff();
    }

    void PartActor::RemoveAllClippingPlanes()
    {
        Geometry->GetMapper()->RemoveAllClippingPlanes();
        if (ElementEdges != nullptr) ElementEdges->GetMapper()->RemoveAllClippingPlanes();
        if (ModelEdges != nullptr) ModelEdges->GetMapper()->RemoveAllClippingPlanes();
    }

    // vtkControl gives a transformed copy the volume grid of the part it was made from, which is moved here as the
    // copy itself was
    void PartActor::SetSectionViewData(vtkUnstructuredGrid* volumeGrid, const double* sectionColor, int hatchIndex,
                                       bool hasVolumeCells)
    {
        // Defer transforming a full copy until a cut actually needs world coordinates.
        SourceVolume = CopyTransform ? volumeGrid : nullptr;
        VolumeGrid = CopyTransform ? nullptr : volumeGrid;
        std::copy(sectionColor, sectionColor + 4, SectionColor);
        HatchIndex = hatchIndex;
        HasVolumeCells = hasVolumeCells;
    }

    vtkUnstructuredGrid* PartActor::GetVolumeGrid()
    {
        if (!VolumeGrid && SourceVolume)
        {
            vtkNew<vtkTransformFilter> gridTransform;
            gridTransform->SetInputData(SourceVolume);
            gridTransform->SetTransform(CopyTransform);
            gridTransform->Update();
            VolumeGrid = vtkUnstructuredGrid::SafeDownCast(gridTransform->GetOutput());
        }
        return VolumeGrid;
    }

    // AddSectionViewHatch: black lines in the plane, formatted with the model edges by UpdateColor
    void PartActor::SetSectionViewHatch(vtkPolyData* hatch, vtkRenderer* renderer)
    {
        vtkNew<vtkPolyDataMapper> mapper;
        mapper->SetInputData(hatch);
        mapper->ScalarVisibilityOff();
        SectionViewHatch = vtkSmartPointer<vtkActor>::New();
        SectionViewHatch->SetMapper(mapper);
        SectionViewHatch->PickableOff();
        SectionViewHatch->SetVisibility(Style.visible != 0);
        renderer->AddActor(SectionViewHatch);
        UpdateColor();
    }

    // vtkMaxActor(data, mapper): no edges and no locator, the drawing fields of the data
    void PartActor::CreateFromMapper(vtkMapper* mapper)
    {
        Geometry = vtkSmartPointer<vtkActor>::New();
        Geometry->SetMapper(mapper);
        Geometry->SetPickable(Style.pickable != 0);
        Geometry->GetProperty()->SetLineWidth(static_cast<float>(Style.line_width));
        Geometry->GetProperty()->SetPointSize(static_cast<float>(Style.node_size));
        UseInfiniteViewer(Geometry);
        UpdateColor();
        Geometry->GetProperty()->SetLighting(Style.lighting != 0);
    }

    // Port of CreateNodalActor. The picking of nodes goes through the parts, so a nodal actor is only pickable when
    // its data says so; ActiViz left it pickable without a locator
    void PartActor::CreateNodal(const vtkn_mesh& geometry)
    {
        vtkNew<vtkDoubleArray> coordinates;
        coordinates->SetNumberOfComponents(3);
        coordinates->SetNumberOfTuples(geometry.point_count);
        if (geometry.point_count > 0)
            std::memcpy(coordinates->GetPointer(0), geometry.coordinates,
                        sizeof(double) * 3 * static_cast<size_t>(geometry.point_count));
        vtkNew<vtkPoints> points;
        points->SetData(coordinates);
        vtkNew<vtkCellArray> vertices;
        for (vtkIdType i = 0; i < geometry.point_count; i++) vertices->InsertNextCell(1, &i);
        vtkNew<vtkPolyData> pointsPolyData;
        pointsPolyData->SetPoints(points);
        pointsPolyData->SetVerts(vertices);
        if (geometry.point_ids != nullptr)
        {
            std::vector<int> pointIds(geometry.point_ids, geometry.point_ids + geometry.point_count);
            pointsPolyData->GetPointData()->SetGlobalIds(ToIdArray(pointIds));
        }
        vtkNew<vtkPolyDataMapper> mapper;
        mapper->SetInputData(pointsPolyData);
        mapper->ScalarVisibilityOff();
        Geometry = vtkSmartPointer<vtkActor>::New();
        Geometry->SetMapper(mapper);
        Geometry->SetPickable(Style.pickable != 0);
        Geometry->GetProperty()->RenderPointsAsSpheresOn();
        DrawPointsAsFlatRoundDots();
        UseInfiniteViewer(Geometry);
    }

    // VTK 5.8 drew a point as a flat round dot at the depth of its center, with a smoothed edge. A sphere imposter
    // writes the depth of its front, so the larger black dot of a reference point covered the colored dot drawn on it,
    // and a dot on a surface came out of it or sank into it as the view zoomed: the depth of the center is written
    // after the sphere's. The imposter keeps or discards a whole pixel, which the multisampling cannot smooth, so a
    // small dot came out square; a pixel on its edge covers the share of its samples that the circle covers instead
    void PartActor::DrawPointsAsFlatRoundDots()
    {
        vtkn::DrawPointsAsFlatRoundDots(Geometry);
    }

    void DrawPointsAsFlatRoundDots(vtkActor* actor)
    {
        vtkOpenGLShaderProperty* shaderProperty = vtkOpenGLShaderProperty::SafeDownCast(actor->GetShaderProperty());
        if (shaderProperty == nullptr) return;
        shaderProperty->AddFragmentShaderReplacement("//VTK::Depth::Impl", true,
                                                     "//VTK::Depth::Impl\n  gl_FragDepth = gl_FragCoord.z;\n", false);
        shaderProperty->AddFragmentShaderReplacement("//VTK::System::Dec", true,
                                                     "//VTK::System::Dec\n#extension GL_ARB_sample_shading : enable\n",
                                                     false);
        shaderProperty->AddFragmentShaderReplacement("if (len2 > 1.0) { discard; }", false,
            "if (len2 > 1.0) { discard; }\n"
            "#ifdef GL_ARB_sample_shading\n"
            "  float dotPixel = 2.0 * fwidth(gl_PointCoord.x);\n"
            "  float dotCoverage = clamp((1.0 - sqrt(len2)) / max(dotPixel, 1e-6), 0.0, 1.0);\n"
            "  gl_SampleMask[0] = (1 << int(dotCoverage * float(gl_NumSamples) + 0.5)) - 1;\n"
            "#endif\n", false);
    }

    // The overlay shares only cell connectivity. Points, normals, mapper and display properties belong to this actor.
    PartActor::PartActor(const vtkn_part_style& style, PartActor& source, const double* coordinates, int pointCount,
                         const int32_t* quads, int quadCount)
        : Style(style)
    {
        bool wire = style.representation == VTKN_REPRESENTATION_WIRE;
        vtkPolyData* topology = wire ? source.GetModelEdgesForHighlight() : source.GetPolyData();
        Require(topology && topology->GetNumberOfPoints() == pointCount, "Unexpected undeformed point count.");
        vtkNew<vtkDoubleArray> values;
        values->SetNumberOfComponents(3);
        values->SetNumberOfTuples(pointCount);
        std::memcpy(values->GetPointer(0), coordinates, sizeof(double) * 3 * static_cast<size_t>(pointCount));
        vtkNew<vtkPoints> points;
        points->SetData(values);
        vtkNew<vtkPolyData> surface;
        surface->SetPoints(points);
        surface->SetVerts(topology->GetVerts());
        surface->SetLines(topology->GetLines());
        vtkCellArray* original = topology->GetPolys();
        surface->SetPolys(original);
        if (quadCount)
        {
            vtkNew<vtkIdList> storage;
            vtkSmartPointer<vtkCellArray> changed;
            for (int i = 0; i < quadCount; i++, quads += 9)
            {
                vtkIdType first = quads[0];
                const int32_t* n = quads + 1;
                Require(first >= 0 && first <= original->GetNumberOfCells() - 6, "Invalid quadratic face offset.");
                for (int j = 0; j < 8; j++)
                    Require(n[j] >= 0 && n[j] < pointCount, "Invalid quadratic face node.");
                // The source's points can move in place. Read its actual split from the first triangle.
                int diagonal = ShorterDiagonal(coordinates, n);
                vtkIdType size;
                const vtkIdType* ids;
                original->GetCellAtId(first, size, ids, storage);
                Require(size == 3, "Expected a triangulated quadratic face.");
                const auto& head = QuadTriangles[diagonal][0];
                if (ids[0] == n[head[0]] && ids[1] == n[head[1]] && ids[2] == n[head[2]]) continue;
                if (!changed)
                {
                    changed = vtkSmartPointer<vtkCellArray>::New();
                    changed->DeepCopy(original);
                    surface->SetPolys(changed);
                }
                for (const auto& t : QuadTriangles[diagonal])
                {
                    vtkIdType triangle[] = { n[t[0]], n[t[1]], n[t[2]] };
                    changed->ReplaceCellAtId(first++, 3, triangle);
                }
            }
        }
        AnimationOriented = !wire && source.AnimationOriented;
        CreateSurface(surface);
        ApplyStyleSizes();
        UpdateColor();
        Geometry->GetProperty()->SetLighting(style.lighting != 0);
    }

    void PartActor::CreateSurface(vtkPolyData* polyActor)
    {
        vtkSmartPointer<vtkDataArray> pointNormals = ComputePointNormals(polyActor, &AnimationOriented);
        if (pointNormals != nullptr) pointNormals->SetName(PointNormalsName);
        polyActor->GetPointData()->SetNormals(pointNormals);
        // The mappers are given their data as it is, so they do not ask their pipeline for it whenever the bounds of
        // the actors are measured, which a view of thousands of actors does for every one of them. The surface is
        // drawn by a poly data mapper, which can hand its point normals to the shader of the nodes
        vtkNew<AnimationMapper> mapper;
        mapper->SetInputData(polyActor);
        mapper->StaticOn();
        // A surface that is not a part, such as the faces of a constraint, covers faces of a part exactly. VTK 5.8
        // drew the later of two equal depths, VTK 9 mixes them, so such a surface is pulled a step in front of the
        // parts (the polygon offset of the view is 1, 1) and stays behind the edge lines
        if (!Style.is_a_part) mapper->SetRelativeCoincidentTopologyPolygonOffsetParameters(-0.5, -1);
        Geometry = vtkSmartPointer<vtkActor>::New();
        Geometry->SetMapper(mapper);
        // A part is picked when it is pickable and its cells carry the element ids
        bool pickable = Style.pickable != 0 && polyActor->GetCellData()->GetGlobalIds() != nullptr;
        Geometry->SetPickable(pickable ? 1 : 0);
        if (pickable)
        {
            CellLocator = vtkSmartPointer<vtkCellLocator>::New();
            CellLocator->SetDataSet(polyActor);
        }
        UseInfiniteViewer(Geometry);
    }

    void PartActor::CreateFromMesh(const vtkn_mesh& geometry, const vtkn_mesh* modelEdges,
                                   const vtkn_mesh* modelEdgesToDraw)
    {
        vtkSmartPointer<vtkPolyData> polyActor;
        vtkSmartPointer<vtkPolyData> polyEdges;
        BuildPolyData(geometry, Style.can_have_element_edges != 0, polyActor, polyEdges, &SourceCells);
        // Moving the points leaves triangle winding unchanged.
        AnimationOriented = polyActor->GetNumberOfPolys() > 0 && AreTrianglesOrientedConsistently(polyActor);
        CreateSurface(polyActor);
        // Element edges
        if (Style.can_have_element_edges)
        {
            vtkNew<vtkDataSetMapper> edgesMapper;
            edgesMapper->SetInputData(polyEdges);
            edgesMapper->StaticOn();
            ElementEdges = vtkSmartPointer<vtkActor>::New();
            ElementEdges->SetMapper(edgesMapper);
            ElementEdges->PickableOff();
        }
        // Model edges; those another part draws are left out of the drawn ones, and the part is highlighted by the
        // ones it owns
        if (modelEdges != nullptr)
        {
            vtkSmartPointer<vtkPolyData> polyModelEdges;
            vtkSmartPointer<vtkPolyData> unused;
            BuildPolyData(*modelEdges, false, polyModelEdges, unused);
            if (modelEdgesToDraw != nullptr)
            {
                ModelEdgesForHighlight = polyModelEdges;
                BuildPolyData(*modelEdgesToDraw, false, polyModelEdges, unused);
            }
            vtkNew<vtkDataSetMapper> modelEdgesMapper;
            modelEdgesMapper->SetInputData(polyModelEdges);
            modelEdgesMapper->StaticOn();
            ModelEdges = vtkSmartPointer<vtkActor>::New();
            ModelEdges->SetMapper(modelEdgesMapper);
            ModelEdges->PickableOff();
            // A part without element edges, such as a geometry part, shows its model edges in the element
            // edges mode
            if (!Style.can_have_element_edges)
            {
                vtkNew<vtkDataSetMapper> elementEdgesMapper;
                elementEdgesMapper->SetInputData(polyModelEdges);
                elementEdgesMapper->StaticOn();
                ElementEdges = vtkSmartPointer<vtkActor>::New();
                ElementEdges->SetMapper(elementEdgesMapper);
                ElementEdges->PickableOff();
            }
        }
    }

    // The time of the last change of what the actor draws: its actors with their properties, their shader
    // properties, their mappers with their clipping planes and color tables, and their data
    vtkMTimeType PartActor::GetDrawnTime()
    {
        vtkMTimeType time = 0;
        for (vtkActor* actor : { Geometry.Get(), ElementEdges.Get(), ModelEdges.Get() })
        {
            if (actor == nullptr) continue;
            time = std::max(time, actor->GetMTime());
            time = std::max(time, actor->GetShaderProperty()->GetMTime());
            vtkMapper* mapper = actor->GetMapper();
            if (mapper == nullptr) continue;
            time = std::max(time, mapper->GetMTime());
            if (mapper->GetNumberOfInputConnections(0) == 0) continue;
            vtkDataObject* data = mapper->GetInputDataObject(0, 0);
            if (data != nullptr) time = std::max(time, data->GetMTime());
        }
        return time;
    }

    void PartActor::MarkAsAdded()
    {
        AddedStyle = Style;
        AddedTime = GetDrawnTime();
    }

    bool PartActor::IsAsAdded()
    {
        if (AddedTime == 0 || std::memcmp(&Style, &AddedStyle, sizeof(vtkn_part_style)) != 0) return false;
        if (PointScalars != nullptr || CellScalars != nullptr || !ColorTable.empty() || HasExtremeNodes) return false;
        if (VolumeGrid != nullptr || SectionViewHatch != nullptr || CopyTransform != nullptr) return false;
        if (SymbolInput != nullptr || !AnimationFrames.empty() || GeometryHiddenBySectionView) return false;
        if (UnformattedPointSize >= 0 || UnformattedLineWidth >= 0) return false;
        return GetDrawnTime() == AddedTime;
    }

    void PartActor::ApplyStyleSizes()
    {
        Geometry->GetProperty()->SetLineWidth(static_cast<float>(Style.line_width));
        bool drawsNodes = Geometry->GetProperty()->GetVertexVisibility() != 0;
        Geometry->GetProperty()->SetPointSize(drawsNodes ? NodeDotSize : static_cast<float>(Style.node_size));
        if (ModelEdges != nullptr) ModelEdges->GetProperty()->SetPointSize(static_cast<float>(Style.node_size));
        if (ElementEdges != nullptr) ElementEdges->GetProperty()->SetPointSize(static_cast<float>(Style.node_size));
    }

    vtkPolyData* PartActor::GetPolyData()
    {
        vtkMapper* mapper = Geometry->GetMapper();
        if (mapper == nullptr) return nullptr;
        if (mapper->GetInputAlgorithm() != nullptr && mapper->GetNumberOfInputConnections(0) > 0)
            mapper->GetInputAlgorithm()->Update();
        return vtkPolyData::SafeDownCast(mapper->GetInput());
    }

    vtkPolyData* PartActor::GetModelEdgesForHighlight()
    {
        if (ModelEdgesForHighlight != nullptr) return ModelEdgesForHighlight;
        if (ModelEdges == nullptr) return nullptr;
        return vtkPolyData::SafeDownCast(ModelEdges->GetMapper()->GetInput());
    }

    bool PartActor::Owns(vtkProp* prop) const
    {
        return prop != nullptr && (prop == Geometry.GetPointer() || prop == ElementEdges.GetPointer() ||
                                   prop == ModelEdges.GetPointer());
    }

    void PartActor::SetPickOpacity()
    {
        if (Geometry->GetProperty()->GetOpacity() != 1) Geometry->GetProperty()->SetOpacity(1);
    }

    PartActor::~PartActor()
    {
        CullBackNodes(false);
    }

    void PartActor::AddTo(vtkRenderer* renderer)
    {
        HostRenderer = renderer;
        renderer->AddActor(Geometry);
        if (ElementEdges != nullptr) renderer->AddActor(ElementEdges);
        if (ModelEdges != nullptr) renderer->AddActor(ModelEdges);
    }

    void PartActor::RemoveFrom(vtkRenderer* renderer)
    {
        CullBackNodes(false);
        HostRenderer = nullptr;
        if (SectionViewHatch != nullptr) renderer->RemoveActor(SectionViewHatch);
        renderer->RemoveActor(Geometry);
        if (ElementEdges != nullptr) renderer->RemoveActor(ElementEdges);
        if (ModelEdges != nullptr) renderer->RemoveActor(ModelEdges);
    }

    void PartActor::SetVisible(bool visible)
    {
        Style.visible = visible ? 1 : 0;
        Geometry->SetVisibility(visible);
        if (SectionViewHatch != nullptr) SectionViewHatch->SetVisibility(visible);
    }

    void PartActor::SetGlobalLighting(double ambient, double diffuse)
    {
        if (!Style.use_global_lighting) return;
        Style.ambient = ambient;
        Style.diffuse = diffuse;
        UpdateColor();
    }

    // Port of vtkMaxActor.UpdateColor without the color table
    void PartActor::UpdateColor()
    {
        // The colors follow from the style, so an actor that is as it was added stays so: its edges get their line
        // width again, which a supersampled view had scaled
        bool asAdded = HasSourceKey() && IsAsAdded();
        const double* color = Style.color;
        double opacity = color[3];
        vtkProperty* property = Geometry->GetProperty();
        if (!ColorTable.empty())
        {
            // VTK 5.8 put the colors of the table into the ambient material color only, so vtkMaxActor bakes the
            // ambient component into them. VTK 9 puts a scalar color into both the ambient and the diffuse color,
            // so the table holds the colors themselves and a cell is lit as a part of its color
            int count = static_cast<int>(ColorTable.size());
            vtkNew<vtkLookupTable> cellLut;
            cellLut->SetNumberOfTableValues(count + 1);
            cellLut->Build();
            // A cell without a color id (-1), such as an element missing a section, is drawn red
            cellLut->SetTableValue(0, 0.9, 0.1, 0.1, 1);
            for (int i = 0; i < count; i++)
                cellLut->SetTableValue(i + 1, ColorTable[i][0], ColorTable[i][1], ColorTable[i][2], 1);
            Geometry->GetMapper()->SetLookupTable(cellLut);
            Geometry->GetMapper()->SetScalarRange(-1, count - 1);
            property->SetAmbient(Style.ambient);
            property->SetDiffuse(Style.diffuse);
            property->SetDiffuseColor(color[0], color[1], color[2]);
            property->SetOpacity(opacity);
            property->SetSpecularColor(color[0], color[1], color[2]);
            property->SetSpecular(0.6);
            property->SetSpecularPower(100);
        }
        else
        {
            property->SetAmbient(Style.ambient);
            property->SetDiffuse(Style.diffuse);
            property->SetOpacity(opacity);
            if (!Style.color_contours)
            {
                property->SetColor(color[0], color[1], color[2]);
                property->SetSpecular(0.6);
                property->SetSpecularPower(100);
            }
            else if (!Style.lighting)
            {
                // VTK 5.8 drew the colors of an unlit actor as they are; VTK 9 adds its ambient and diffuse parts
                property->SetColor(1, 1, 1);
                property->SetAmbient(0);
                property->SetDiffuse(1);
            }
            else
            {
                property->SetAmbientColor(1, 1, 1);
                // VTK 5.8 lit the colors of the results with the default global ambient light of OpenGL (0.2) on
                // top of the ambient of the actor; VTK 9 has no global ambient light
                property->SetAmbient(Style.ambient * 1.2);
            }
        }
        //
        // vtkControl asks for 0.8 px model edges and 0.5 px element edges, which VTK 5.8 drew one pixel wide
        FormatModelEdges();
        if (SectionViewHatch != nullptr) SetEdgeLine(SectionViewHatch, 1.0, opacity * 0.7);
        if (ElementEdges != nullptr) SetEdgeLine(ElementEdges, 1.0, opacity * 0.4);
        if (Style.has_backface_color && !Style.backface_culling)
        {
            vtkNew<vtkProperty> backface;
            backface->SetAmbient(Style.ambient);
            backface->SetDiffuse(Style.diffuse);
            backface->SetOpacity(Style.backface_color[3]);
            if (!Style.color_contours)
            {
                backface->SetColor(Style.backface_color[0], Style.backface_color[1], Style.backface_color[2]);
                backface->SetSpecular(0.6);
                backface->SetSpecularPower(100);
            }
            else backface->SetAmbientColor(1, 1, 1);
            Geometry->SetBackfaceProperty(backface);
        }
        if (asAdded) MarkAsAdded();
    }

    void PartActor::SetPointScalars(const float* values, int count, const vtkn_extreme_nodes* extremes)
    {
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        Require(polyData != nullptr, "The actor has no point data for scalars.");
        if (values == nullptr)
        {
            polyData->GetPointData()->RemoveArray("scalars");
            PointScalars = nullptr;
            HasExtremeNodes = false;
            Extremes = {};
            Geometry->GetMapper()->SetInterpolateScalarsBeforeMapping(0);
            return;
        }
        Require(count == polyData->GetNumberOfPoints(), "There must be one scalar value per point of the actor.");
        // Transformed actors can share a scalar array. Replace changed data without mutating any copies.
        if (!Glyph || !PointScalars || count == 0 || PointScalars->GetNumberOfValues() != count ||
            polyData->GetPointData()->GetScalars() != PointScalars.GetPointer() ||
            std::memcmp(PointScalars->GetPointer(0), values, sizeof(float) * count) != 0)
        {
            PointScalars = vtkSmartPointer<vtkFloatArray>::New();
            PointScalars->SetName("scalars");
            PointScalars->SetNumberOfValues(count);
            if (count > 0) std::copy_n(values, count, PointScalars->GetPointer(0));
            polyData->GetPointData()->SetScalars(PointScalars);
        }
        HasExtremeNodes = extremes != nullptr;
        if (extremes != nullptr) Extremes = *extremes;
    }

    // Port of the cell scalars of CreatePolyFromData and of the color table of vtkMaxActor: each triangle, line
    // and vertex takes the value of the cell it came from
    void PartActor::SetCellColors(const float* values, int count, const double* rgb, int rgbCount)
    {
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        Require(polyData != nullptr, "The actor has no cell data for colors.");
        if (values != nullptr)
        {
            CellScalars = vtkSmartPointer<vtkFloatArray>::New();
            CellScalars->SetNumberOfValues(static_cast<vtkIdType>(SourceCells.size()));
            for (size_t i = 0; i < SourceCells.size(); i++)
            {
                int source = SourceCells[i];
                Require(source < count, "There must be one value per cell of the actor.");
                CellScalars->SetValue(static_cast<vtkIdType>(i), values[source]);
            }
            polyData->GetCellData()->SetScalars(CellScalars);
        }
        ColorTable.clear();
        for (int i = 0; i < rgbCount; i++) ColorTable.push_back({ rgb[3 * i], rgb[3 * i + 1], rgb[3 * i + 2] });
        UpdateColor();
    }

    // The actor part of UpdateScalarFormatting: with color contours the result values are the active scalars and
    // are interpolated before mapping; without them no point scalars are active and the actor takes its colors
    void PartActor::ApplyScalarVisibility()
    {
        vtkPolyData* polyData = vtkPolyData::SafeDownCast(Geometry->GetMapper()->GetInput());
        if (polyData == nullptr) return;
        vtkMapper* mapper = Geometry->GetMapper();
        if (Style.color_contours)
        {
            if (PointScalars != nullptr) polyData->GetPointData()->SetActiveScalars("scalars");
            if (mapper->GetInterpolateScalarsBeforeMapping() != 1) mapper->SetInterpolateScalarsBeforeMapping(1);
        }
        else
        {
            polyData->GetPointData()->SetActiveScalars("none");
            if (mapper->GetInterpolateScalarsBeforeMapping() != 0) mapper->SetInterpolateScalarsBeforeMapping(0);
            UpdateColor();
        }
    }

    void PartActor::SetResultLookupTable(vtkLookupTable* lookupTable, const double range[2])
    {
        vtkMapper* mapper = Geometry->GetMapper();
        mapper->SetScalarRange(range[0], range[1]);
        mapper->SetLookupTable(lookupTable);
    }

    void PartActor::ApplyEdgesVisibility(vtkn_edges_visibility edgesVisibility)
    {
        ApplyEdgesVisibility(edgesVisibility, VTKN_LAYER_BASE, false);
    }

    // Port of ApplyEdgeVisibilityAndBackfaceCullingToActor, ...ToActorEdges and ...ToModelEdges. The overlay layer
    // keeps the formatting of its geometry
    void PartActor::ApplyEdgesVisibility(vtkn_edges_visibility edgesVisibility, vtkn_layer layer,
                                         bool sectionViewActive)
    {
        AppliedEdgesVisibility = edgesVisibility;
        AppliedSectionViewActive = sectionViewActive;
        bool visible = Style.visible != 0 && !GeometryHiddenBySectionView;
        if (layer != VTKN_LAYER_OVERLAY)
        {
            vtkProperty* property = Geometry->GetProperty();
            if (!Style.use_edge_visibility) Geometry->SetVisibility(visible);
            else
            {
                if (edgesVisibility == VTKN_EDGES_ELEMENT_EDGES) property->SetInterpolationToFlat();
                else property->SetInterpolationToPhong();
                //
                if (edgesVisibility == VTKN_EDGES_WIREFRAME && layer == VTKN_LAYER_BASE) Geometry->VisibilityOff();
                else
                {
                    property->SetRepresentationToSurface();
                    Geometry->SetVisibility(visible);
                    property->SetBackfaceCulling(Style.backface_culling != 0);
                    if (Style.representation == VTKN_REPRESENTATION_SOLID_AS_SHELL && sectionViewActive)
                        property->BackfaceCullingOff();
                }
            }
            ApplyNodesVisibility(layer);
        }
        // The edges of an actor outside the base layer follow the edges mode only
        bool edgesVisible = layer != VTKN_LAYER_BASE || visible;
        if (ModelEdges != nullptr)
        {
            ModelEdges->SetVisibility(edgesVisible && (edgesVisibility == VTKN_EDGES_MODEL_EDGES ||
                                                       edgesVisibility == VTKN_EDGES_WIREFRAME ||
                                                       IsOutlineFillingSectionCrack()));
            ModelEdges->GetProperty()->BackfaceCullingOn();
            FormatModelEdges();
        }
        if (ElementEdges != nullptr)
        {
            ElementEdges->SetVisibility(edgesVisible && edgesVisibility == VTKN_EDGES_ELEMENT_EDGES &&
                                        !ElementEdgesDrawnByParts);
            ElementEdges->GetProperty()->BackfaceCullingOn();
        }
    }

    // A section of contours has no single color to fill the crack with
    bool PartActor::IsOutlineFillingSectionCrack() const
    {
        return OutlineFillsSectionCrack && AppliedEdgesVisibility == VTKN_EDGES_NONE && !Style.color_contours;
    }

    // vtkControl asks for 0.8 px model edges, which VTK 5.8 drew one pixel wide. An outline that fills the crack
    // carries the normal of the section, so with the material of the section it is lit as the section beside it
    void PartActor::FormatModelEdges()
    {
        if (ModelEdges == nullptr) return;
        if (!IsOutlineFillingSectionCrack()) SetEdgeLine(ModelEdges, 1.0, Style.color[3] * 0.7);
        else
        {
            vtkProperty* property = ModelEdges->GetProperty();
            property->DeepCopy(Geometry->GetProperty());
            property->SetVertexVisibility(false);
            property->SetRenderPointsAsSpheres(false);
            property->SetLineWidth(1.0f);
        }
    }

    // The surface triangles are built on every node of an element, the midside nodes included, so the vertices of
    // the surface are its nodes. VTK draws them over the faces with the point offset of the coincident topology
    void PartActor::ApplyNodesVisibility(vtkn_layer layer)
    {
        bool drawNodes = NodesVisible && layer == VTKN_LAYER_BASE && (Style.is_a_part != 0 || DrawsNodesOfPart) &&
                         Style.can_have_element_edges != 0;
        vtkProperty* property = Geometry->GetProperty();
        if (static_cast<bool>(property->GetVertexVisibility()) != drawNodes)
        {
            property->SetVertexVisibility(drawNodes);
            property->SetRenderPointsAsSpheres(drawNodes);
            property->SetVertexColor(0.25, 0.25, 0.25);
            property->SetPointSize(drawNodes ? NodeDotSize : static_cast<float>(Style.node_size));
            FlattenNodeDots(drawNodes);
        }
        CullBackNodes(drawNodes && Style.backface_culling != 0);
    }

    // A sphere imposter writes the depth of its front, a whole dot radius in front of its node, which on a thin wall
    // is more than the wall is thick. The dots are kept at the depth of their nodes with a quarter of that radius in
    // front, which the surfaces, pushed back by the polygon offset of the view, still leave uncovered on a slope
    void PartActor::FlattenNodeDots(bool flatten)
    {
        vtkOpenGLShaderProperty* shaderProperty = vtkOpenGLShaderProperty::SafeDownCast(Geometry->GetShaderProperty());
        if (shaderProperty == nullptr) return;
        const char* sphereDepth = "gl_FragDepth = gl_FragCoord.z + normalVCVSOutput.z*ZCalcS*ZCalcR;";
        if (flatten)
            shaderProperty->AddFragmentShaderReplacement(sphereDepth, false,
                "gl_FragDepth = gl_FragCoord.z + 0.25*ZCalcS*ZCalcR;", false);
        else shaderProperty->ClearFragmentShaderReplacement(sphereDepth, false);
    }

    // A dot is drawn a little in front of the surface so that the surface does not cover it, which on a thin wall
    // put the nodes of the back wall in front of the front wall. The surface of a solid faces outwards, so the node
    // whose normal turns away from the camera is on a back face and its dot is left out. The view direction comes
    // from the camera before every render; the copies of the mapper's coordinates are shifted and scaled, so the
    // matrices of the shader cannot turn a normal into it
    void PartActor::CullBackNodes(bool cull)
    {
        if (cull == BackNodesCulled) return;
        vtkPolyDataMapper* mapper = vtkPolyDataMapper::SafeDownCast(Geometry->GetMapper());
        vtkOpenGLShaderProperty* shaderProperty = vtkOpenGLShaderProperty::SafeDownCast(Geometry->GetShaderProperty());
        if (cull && (mapper == nullptr || shaderProperty == nullptr || HostRenderer == nullptr)) return;
        BackNodesCulled = cull;
        if (cull)
        {
            mapper->MapDataArrayToVertexAttribute("nodeNormalMC", PointNormalsName,
                                                  vtkDataObject::FIELD_ASSOCIATION_POINTS, -1);
            shaderProperty->GetVertexCustomUniforms()->SetUniform3f("nodeTowardCamera", TowardCamera().data());
            shaderProperty->AddVertexShaderReplacement("//VTK::Normal::Dec", false,
                "//VTK::Normal::Dec\nin vec3 nodeNormalMC;\nout float nodeFacing;\n", false);
            shaderProperty->AddVertexShaderReplacement("//VTK::Normal::Impl", false,
                "//VTK::Normal::Impl\n  nodeFacing = dot(nodeNormalMC, nodeTowardCamera);\n", false);
            shaderProperty->AddFragmentShaderReplacement("uniform float ZCalcS;", false,
                "uniform float ZCalcS;\nin float nodeFacing;\n", false);
            shaderProperty->AddFragmentShaderReplacement("if (len2 > 1.0) { discard; }", false,
                "if (len2 > 1.0) { discard; }\n  if (nodeFacing < -0.25) { discard; }\n", false);
            vtkNew<vtkCallbackCommand> callback;
            callback->SetClientData(this);
            callback->SetCallback([](vtkObject*, unsigned long, void* clientData, void*) {
                PartActor* actor = static_cast<PartActor*>(clientData);
                vtkOpenGLShaderProperty* property =
                    vtkOpenGLShaderProperty::SafeDownCast(actor->Geometry->GetShaderProperty());
                if (property == nullptr) return;
                property->GetVertexCustomUniforms()->SetUniform3f("nodeTowardCamera", actor->TowardCamera().data());
            });
            CameraObserverTag = HostRenderer->AddObserver(vtkCommand::StartEvent, callback);
        }
        else
        {
            if (mapper != nullptr) mapper->RemoveVertexAttributeMapping("nodeNormalMC");
            if (shaderProperty != nullptr)
            {
                shaderProperty->GetVertexCustomUniforms()->RemoveUniform("nodeTowardCamera");
                shaderProperty->ClearVertexShaderReplacement("//VTK::Normal::Dec", false);
                shaderProperty->ClearVertexShaderReplacement("//VTK::Normal::Impl", false);
                shaderProperty->ClearFragmentShaderReplacement("uniform float ZCalcS;", false);
                shaderProperty->ClearFragmentShaderReplacement("if (len2 > 1.0) { discard; }", false);
            }
            if (HostRenderer != nullptr) HostRenderer->RemoveObserver(CameraObserverTag);
            CameraObserverTag = 0;
        }
    }

    std::array<float, 3> PartActor::TowardCamera() const
    {
        std::array<float, 3> toward = { { 0, 0, 1 } };
        vtkCamera* camera = HostRenderer != nullptr ? HostRenderer->GetActiveCamera() : nullptr;
        if (camera == nullptr) return toward;
        const double* direction = camera->GetDirectionOfProjection();
        for (int i = 0; i < 3; i++) toward[i] = static_cast<float>(-direction[i]);
        return toward;
    }

    // Nodes, edges and symbols in the full highlight color, selected surfaces as a lit see-through tint of it that
    // leaves the shape beneath readable, elements and parts solid and lit as the mouse highlight, every point larger
    // and a line of the default width as thick as the outline of a selection
    void PartActor::ApplySelectionFormatting(const HighlightColors& colors)
    {
        if (Style.keep_own_color) return;
        vtkPolyData* polyData = GetPolyData();
        bool onlyEdges = true;
        bool onlyNodes = true;
        if (polyData != nullptr)
        {
            vtkNew<vtkCellTypes> types;
            polyData->GetDistinctCellTypes(types);
            for (vtkIdType i = 0; i < types->GetNumberOfTypes(); i++)
            {
                unsigned char cellType = types->GetCellType(i);
                if (cellType != VTK_LINE && cellType != VTK_QUADRATIC_EDGE) onlyEdges = false;
                if (cellType != VTK_VERTEX) onlyNodes = false;
            }
        }
        bool tint = !onlyNodes && !onlyEdges && Style.selection_tint != 0;
        double ambient = onlyNodes || onlyEdges ? 1 : tint ? 0.6 : 0.5;
        double diffuse = onlyNodes || onlyEdges ? 1 : tint ? 0.6 : 1;
        vtkProperty* property = Geometry->GetProperty();
        if (UnformattedPointSize < 0)
        {
            UnformattedPointSize = property->GetPointSize();
            UnformattedLineWidth = property->GetLineWidth();
        }
        float pointSize = UnformattedPointSize + 2;
        if (onlyNodes && !Style.draw_on_geometry) pointSize = std::max(1.0f, pointSize - SelectionNodeHaloSize);
        property->SetPointSize(pointSize);
        const double* color = Style.use_secondary_highlight_color ? colors.Secondary : colors.Primary;
        property->SetColor(color[0], color[1], color[2]);
        property->SetAmbient(ambient);
        property->SetDiffuse(diffuse);
        // Lines and dots in the full highlight color: VTK 9 adds the ambient and the diffuse part of an unlit actor,
        // and of a lit line with both at one, which doubled the highlight color to white (the secondary violet; the
        // primary red only saturated), where VTK 5.8 drew it as it is
        if (!property->GetLighting() || onlyEdges || onlyNodes)
        {
            property->LightingOff();
            property->SetAmbient(0);
            property->SetDiffuse(1);
        }
        if (UnformattedLineWidth == 1) property->SetLineWidth(SelectionLineWidth);
        property->SetOpacity(tint ? SelectionTintOpacity : 1);
        // A see-through tint does not hide the surface of a boundary condition or a load it covers, which lies a step
        // in front of the parts as it does; it is pulled a step further, in front of it
        if (tint) Geometry->GetMapper()->SetRelativeCoincidentTopologyPolygonOffsetParameters(-1, -2);
        // The lines and dots of the secondary color, as the small features of a highlighted part, lie on those of the
        // primary color and are pulled a step in front of them, so that up close the two do not take turns
        if (Style.use_secondary_highlight_color)
        {
            Geometry->GetMapper()->SetRelativeCoincidentTopologyLineOffsetParameters(0, -2);
            Geometry->GetMapper()->SetRelativeCoincidentTopologyPointOffsetParameter(-2);
        }
        Geometry->PickableOff();
    }
}
