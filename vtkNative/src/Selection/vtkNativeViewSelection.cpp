// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
//
// The id resolution of the Selection region of vtkControl, the step after a pick: the surface cell closest to a
// point with its nodes (GetGeometryPickProperties, GetNodeIdOnCellFaceClosestToPoint), the closest cells on named
// parts (GetClosestCellsOnActors), and the nodes and elements of a part's volume grid inside a frustum
// (GetPointAndCellIdsInsideFrustum). The volume grids come from the caller, as vtkMaxActor takes them from the data
// its provider returns; which nodes, edges or surfaces the ids mean is decided by the caller.
#include "vtkNativeView.h"
#include "vtkNativeError.h"

#include <vtkCell.h>
#include <vtkCellArray.h>
#include <vtkCellData.h>
#include <vtkUnsignedCharArray.h>
#include <vtkCellType.h>
#include <vtkDataArray.h>
#include <vtkDoubleArray.h>
#include <vtkFloatArray.h>
#include <vtkFieldData.h>
#include <vtkFrustumSelector.h>
#include <vtkIdTypeArray.h>
#include <vtkIntArray.h>
#include <vtkNew.h>
#include <vtkObjectFactory.h>
#include <vtkPlanes.h>
#include <vtkPointData.h>
#include <vtkPoints.h>
#include <vtkSTLWriter.h>
#include <vtkSignedCharArray.h>
#include <vtkWindowedSincPolyDataFilter.h>

#include <algorithm>
#include <cfloat>
#include <cmath>

namespace vtkn
{
    namespace
    {
        // vtkExtractSelectedFrustum, which vtkControl uses, is gone in VTK 9.7; vtkFrustumSelector holds its point
        // and cell tests (a point inside every plane; a cell inside or crossing the frustum) behind protected methods
        class FrustumTest : public vtkFrustumSelector
        {
        public:
            static FrustumTest* New();
            vtkTypeMacro(FrustumTest, vtkFrustumSelector);
            void SelectCells(vtkDataSet* input, vtkSignedCharArray* inside) { ComputeSelectedCells(input, inside); }

        protected:
            FrustumTest() = default;
        };
        vtkStandardNewMacro(FrustumTest);

        vtkSmartPointer<vtkIdTypeArray> ToIdArray(const int32_t* values, int count)
        {
            vtkSmartPointer<vtkIdTypeArray> array = vtkSmartPointer<vtkIdTypeArray>::New();
            array->SetNumberOfValues(count);
            for (int i = 0; i < count; i++) array->SetValue(i, values[i]);
            return array;
        }

        // Port of GetCellNormal: the normal of the first three points
        void GetCellNormal(vtkCell* cell, double normal[3])
        {
            normal[0] = normal[1] = normal[2] = 0;
            vtkPoints* points = cell->GetPoints();
            if (points == nullptr || points->GetNumberOfPoints() < 3) return;
            double p0[3];
            double p1[3];
            double p2[3];
            points->GetPoint(0, p0);
            points->GetPoint(1, p1);
            points->GetPoint(2, p2);
            double a[3] = { p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2] };
            double b[3] = { p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2] };
            double n[3] = { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            double length = std::sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
            if (length == 0) return;
            for (int i = 0; i < 3; i++) normal[i] = n[i] / length;
        }
    }

    // Port of the GetGlobalCellIdClosestTo3DPoint overload over all visible parts, with the cell it found: the
    // node ids of the surface cell are the global point ids of its points (GetCellFaceNodeIds) and their
    // coordinates those of GetCellFaceNodeCoor
    void View::GetClosestCell(double point[3], double maxDistance, const std::set<std::string>* selectableParts,
                              vtkn_closest_cell& cell)
    {
        cell.element_id = -1;
        cell.node_count = 0;
        PartActor* closestPart = nullptr;
        vtkIdType closestCellId = -1;
        double minDistance = DBL_MAX;
        double pointOut[3] = { 0, 0, 0 };
        for (const auto& entry : Parts)
        {
            PartActor* part = entry.second.get();
            bool visible = selectableParts != nullptr ? selectableParts->count(entry.first) > 0
                                                      : part->GetGeometry()->GetVisibility() != 0;
            vtkCellLocator* locator = part->GetCellLocator();
            if (visible && locator != nullptr)
            {
                double closestPoint[3];
                vtkIdType localCellId = -1;
                int subId = -1;
                double distance2 = -1;
                locator->FindClosestPoint(point, closestPoint, localCellId, subId, distance2);
                if (distance2 >= 0 && distance2 < minDistance)
                {
                    minDistance = distance2;
                    closestPart = part;
                    closestCellId = localCellId;
                    std::copy(closestPoint, closestPoint + 3, pointOut);
                }
            }
            if (minDistance == 0) break;
        }
        if (closestPart == nullptr) return;
        // The cell is reported also beyond the distance, with no element id and the point where it was
        vtkDataSet* dataSet = closestPart->GetCellLocator()->GetDataSet();
        vtkCell* surfaceCell = dataSet->GetCell(closestCellId);
        vtkDataArray* pointIds = dataSet->GetPointData()->GetGlobalIds();
        int count = static_cast<int>(surfaceCell->GetNumberOfPoints());
        Require(count <= 8, "A surface cell has more than eight nodes.");
        Require(pointIds != nullptr, "The surface of a part carries no node ids.");
        cell.node_count = count;
        for (int i = 0; i < count; i++)
        {
            cell.node_ids[i] = static_cast<int32_t>(pointIds->GetTuple1(surfaceCell->GetPointId(i)));
            surfaceCell->GetPoints()->GetPoint(i, cell.node_coordinates + 3 * i);
        }
        std::copy(point, point + 3, cell.point);
        if (maxDistance >= 0 && minDistance > maxDistance * maxDistance) return;
        cell.element_id = static_cast<int32_t>(dataSet->GetCellData()->GetGlobalIds()->GetTuple1(closestCellId));
        std::copy(pointOut, pointOut + 3, point);
        std::copy(pointOut, pointOut + 3, cell.point);
    }

    // Port of GetClosestCellsOnActors
    void View::GetClosestCellsOnParts(const double point[3], const std::vector<std::string>& names, double* distances,
                                      double* normals)
    {
        double x[3] = { point[0], point[1], point[2] };
        for (size_t i = 0; i < names.size(); i++)
        {
            distances[i] = -1;
            std::fill(normals + 3 * i, normals + 3 * i + 3, 0.0);
            auto found = Parts.find(names[i]);
            if (found == Parts.end() || found->second->GetCellLocator() == nullptr) continue;
            vtkCellLocator* locator = found->second->GetCellLocator();
            double closestPoint[3];
            vtkIdType localCellId = -1;
            int subId = -1;
            double distance2 = -1;
            locator->FindClosestPoint(x, closestPoint, localCellId, subId, distance2);
            if (distance2 < 0 || localCellId < 0) continue;
            distances[i] = std::sqrt(distance2);
            GetCellNormal(locator->GetDataSet()->GetCell(localCellId), normals + 3 * i);
        }
    }

    double View::GetSelectionPrecisionInModel(int selectionDistance)
    {
        return GetSelectionPrecision(selectionDistance);
    }

    void View::GetPartBounds(const std::string& name, double bounds[6])
    {
        auto found = Parts.find(name);
        if (found == Parts.end()) throw Error(VTKN_ERROR_NOT_FOUND, "No part is named '" + name + "'.");
        found->second->GetGeometry()->GetBounds(bounds);
    }

    // Port of vtkMaxActor.Smooth: the surface of the part smoothed by a windowed sinc filter, written as STL, which
    // SmoothGeometryPart of the Controller imports again
    void View::SmoothPartToStl(const std::string& name, const std::string& fileName)
    {
        auto found = Parts.find(name);
        if (found == Parts.end()) throw Error(VTKN_ERROR_NOT_FOUND, "No part is named '" + name + "'.");
        vtkNew<vtkWindowedSincPolyDataFilter> smoother;
        smoother->SetInputData(found->second->GetPolyData());
        smoother->NormalizeCoordinatesOn();
        smoother->SetNumberOfIterations(20);
        smoother->BoundarySmoothingOn();
        smoother->FeatureEdgeSmoothingOn();
        smoother->SetFeatureAngle(360.0);
        smoother->SetPassBand(0.1);
        smoother->NonManifoldSmoothingOn();
        vtkNew<vtkSTLWriter> writer;
        writer->SetFileName(fileName.c_str());
        writer->SetInputConnection(smoother->GetOutputPort());
        if (writer->Write() != 1)
            throw Error(VTKN_ERROR_VTK, "The smoothed part could not be written to '" + fileName + "'.");
    }

    // Port of AddNodeAndCellDataToGrid for the volume grid: the cells as they are, with the node and element ids
    void View::SetVolumeGrid(const std::string& name, const vtkn_mesh* grid)
    {
        if (grid == nullptr)
        {
            VolumeGrids.erase(name);
            return;
        }
        CheckMesh(*grid, "volume grid");
        Require(grid->point_ids != nullptr && grid->cell_ids != nullptr, "A volume grid needs its node and element ids.");
        vtkNew<vtkPoints> points;
        points->SetDataTypeToFloat();
        points->SetNumberOfPoints(grid->point_count);
        for (int i = 0; i < grid->point_count; i++) points->SetPoint(i, grid->coordinates + 3 * i);
        vtkSmartPointer<vtkUnstructuredGrid> volumeGrid = vtkSmartPointer<vtkUnstructuredGrid>::New();
        volumeGrid->SetPoints(points);
        // The input length and all local point indices are int32. Keep exact-sized 32-bit
        // offsets and connectivity instead of growing vtkIdType arrays during insertion.
        vtkNew<vtkCellArray::AOSArray32> offsets;
        vtkNew<vtkCellArray::AOSArray32> indices;
        vtkNew<vtkUnsignedCharArray> types;
        offsets->SetNumberOfValues(static_cast<vtkIdType>(grid->cell_count) + 1);
        indices->SetNumberOfValues(grid->cells_length - grid->cell_count);
        types->SetNumberOfValues(grid->cell_count);
        int start = 0;
        offsets->SetValue(0, 0);
        for (int i = 0, cell = 0; i < grid->cells_length; ++cell)
        {
            int count = grid->cells[i++];
            std::copy_n(grid->cells + i, count, indices->GetPointer(start));
            start += count;
            i += count;
            offsets->SetValue(cell + 1, start);
            types->SetValue(cell, grid->cell_types[cell]);
        }
        vtkNew<vtkCellArray> connectivity;
        connectivity->SetData(offsets, indices);
        volumeGrid->SetCells(types, connectivity);
        volumeGrid->GetPointData()->SetGlobalIds(ToIdArray(grid->point_ids, grid->point_count));
        volumeGrid->GetCellData()->SetGlobalIds(ToIdArray(grid->cell_ids, grid->cell_count));
        VolumeGrids[name] = volumeGrid;
    }

    void View::UpdateVolumePoints(const std::string& name, const double* xyz, int count)
    {
        auto found = VolumeGrids.find(name);
        Require(found != VolumeGrids.end(), "Missing animation volume grid.");
        vtkUnstructuredGrid* grid = found->second;
        Require(xyz && count == grid->GetNumberOfPoints(), "Invalid animation volume point count.");
        auto points = grid->GetPoints();
        auto values = vtkFloatArray::SafeDownCast(points->GetData());
        float* output = values->GetPointer(0);
        for (vtkIdType i = 0; i < 3LL * count; ++i) output[i] = static_cast<float>(xyz[i]);
        values->Modified();
        points->Modified();
        grid->GetFieldData()->RemoveArray("PointBlocks");
        grid->GetFieldData()->RemoveArray("CellBlocks");
        grid->Modified();
    }

    constexpr vtkIdType BlockSize = 128;

    // Coordinate updates invalidate both arrays. Build cell bounds only on the first element query.
    static const float* BlockBounds(vtkUnstructuredGrid* grid, const float* xyz, bool cells)
    {
        vtkIdType count = cells ? grid->GetNumberOfCells() : grid->GetNumberOfPoints();
        if (count < 4096) return nullptr;
        const char* key = cells ? "CellBlocks" : "PointBlocks";
        auto fields = grid->GetFieldData();
        auto cached = vtkFloatArray::SafeDownCast(fields->GetArray(key));
        if (cached) return cached->GetPointer(0);
        vtkNew<vtkFloatArray> blocks;
        blocks->SetName(key);
        blocks->SetNumberOfComponents(6);
        blocks->SetNumberOfTuples((count + BlockSize - 1) / BlockSize);
        auto offsets = cells ? grid->GetCells()->GetOffsetsAOSArray32()->GetPointer(0) : nullptr;
        auto indices = cells ? grid->GetCells()->GetConnectivityAOSArray32()->GetPointer(0) : nullptr;
        float* b = blocks->GetPointer(0);
        for (vtkIdType start = 0; start < count; start += BlockSize, b += 6)
        {
            vtkIdType end = std::min(start + BlockSize, count);
            b[0] = b[2] = b[4] = FLT_MAX;
            b[1] = b[3] = b[5] = -FLT_MAX;
            vtkIdType last = cells ? offsets[end] : end;
            for (vtkIdType k = cells ? offsets[start] : start; k < last; ++k)
            {
                const float* p = xyz + 3LL * (cells ? indices[k] : k);
                for (int a = 0; a < 3; ++a)
                {
                    b[2 * a] = std::min(b[2 * a], p[a]);
                    b[2 * a + 1] = std::max(b[2 * a + 1], p[a]);
                }
            }
        }
        fields->AddArray(blocks);
        return blocks->GetPointer(0);
    }

    // Negative means ambiguous, zero means inside, otherwise return a common rejecting plane.
    template<typename T>
    static int BoxMask(const T* bounds, const double* planes, const double origin[][3])
    {
        int mask = 0;
        for (int j = 0; j < 6; ++j)
        {
            const double* n = planes + 6 * j + 3;
            double nearDistance = 0, farDistance = 0;
            for (int axis = 0; axis < 3; ++axis)
            {
                int k = 2 * axis + (n[axis] < 0 ? 1 : 0);
                nearDistance += n[axis] * (bounds[k] - origin[j][axis]);
                farDistance += n[axis] * (bounds[k ^ 1] - origin[j][axis]);
            }
            if (nearDistance > 0) return 1 << j;
            if (farDistance >= 0) mask = -1;
        }
        return mask;
    }

    // The extraction of GetPointAndCellIdsInsideFrustum: the points inside every plane, and the cells inside or
    // crossing the frustum
    void View::GetIdsInsideFrustum(const std::string& name, const double* planes, int planeCount,
                                   std::vector<int>& pointIds, std::vector<int>& cellIds, bool nodesOnly)
    {
        auto found = VolumeGrids.find(name);
        if (found == VolumeGrids.end()) throw Error(VTKN_ERROR_NOT_FOUND, "No volume grid is set for '" + name + "'.");
        Require(planeCount == 6, "A frustum has six planes.");
        vtkUnstructuredGrid* grid = found->second;
        //
        vtkNew<vtkPoints> origins;
        vtkNew<vtkDoubleArray> normals;
        normals->SetNumberOfComponents(3);
        for (int i = 0; i < planeCount; i++)
        {
            origins->InsertNextPoint(planes + 6 * i);
            normals->InsertNextTuple(planes + 6 * i + 3);
        }
        vtkNew<vtkPlanes> frustum;
        frustum->SetPoints(origins);
        frustum->SetNormals(normals);
        vtkNew<FrustumTest> test;
        test->SetFrustum(frustum);
        //
        // Keep only a sparse preview. Both arrays are owned by this grid and replaced on the next query.
        auto fields = grid->GetFieldData();
        fields->RemoveArray("PreviewNodes");
        fields->RemoveArray("PreviewCells");
        vtkNew<vtkIntArray> pointIndices;
        vtkNew<vtkIntArray> cellIndices;
        pointIndices->SetName("PreviewNodes");
        cellIndices->SetName("PreviewCells");
        auto addPoint = [&](vtkIdType index, int label)
        {
            if (pointIds.size() < 32768) pointIndices->InsertNextValue(static_cast<int>(index));
            pointIds.push_back(label);
        };
        pointIds.clear();
        cellIds.clear();
        // Use the same single-precision origins and grid points as VTK, with double-precision normals.
        double origin[6][3];
        for (int j = 0; j < 6; ++j) origins->GetPoint(j, origin[j]);
        const float* xyz = vtkFloatArray::SafeDownCast(grid->GetPoints()->GetData())->GetPointer(0);
        const vtkIdType* labels = vtkIdTypeArray::SafeDownCast(grid->GetPointData()->GetGlobalIds())->GetPointer(0);
        std::vector<unsigned char> outside;
        if (!nodesOnly) outside.resize(grid->GetNumberOfPoints());
        const float* pointBlocks = BlockBounds(grid, xyz, false);
        for (vtkIdType i = 0; i < grid->GetNumberOfPoints(); ++i)
        {
            if (pointBlocks && i % BlockSize == 0)
            {
                int block = BoxMask(pointBlocks + 6 * (i / BlockSize), planes, origin);
                if (block >= 0)
                {
                    vtkIdType end = std::min(i + BlockSize, grid->GetNumberOfPoints());
                    if (!nodesOnly) std::fill(outside.begin() + i, outside.begin() + end, static_cast<unsigned char>(block));
                    if (!block)
                        for (vtkIdType k = i; k < end; ++k) addPoint(k, static_cast<int>(labels[k]));
                    i = end - 1;
                    continue;
                }
            }
            unsigned char mask = 0;
            const float* p = xyz + 3 * i;
            int j = 0;
            for (; j < 6; ++j)
            {
                const double* n = planes + 6 * j + 3;
                double distance = n[0] * (p[0] - origin[j][0]) + n[1] * (p[1] - origin[j][1]) +
                                  n[2] * (p[2] - origin[j][2]);
                if (distance >= 0)
                {
                    mask |= distance == 0 ? 128 : static_cast<unsigned char>(1 << j);
                    if (nodesOnly) break;
                }
            }
            if (!nodesOnly) outside[i] = mask;
            if (mask == 0) addPoint(i, static_cast<int>(labels[i]));
        }
        if (!pointIds.empty() && pointIds.size() <= 32768) fields->AddArray(pointIndices);
        if (nodesOnly) return;
        // A common outside plane rejects a linear cell. Keep VTK's intersection test for boundary
        // cells and higher-order shapes. The subset shares the points and keeps the original cell order.
        vtkNew<vtkSignedCharArray> insideCells;
        const vtkIdType* elements = vtkIdTypeArray::SafeDownCast(grid->GetCellData()->GetGlobalIds())->GetPointer(0);
        vtkNew<vtkUnstructuredGrid> boundary;
        boundary->SetPoints(grid->GetPoints());
        boundary->Allocate(256);
        // The volume upload uses packed 32-bit cells. Expand indices to vtkIdType only for the VTK subset.
        auto offsets = grid->GetCells()->GetOffsetsAOSArray32();
        auto packed = grid->GetCells()->GetConnectivityAOSArray32();
        if (!offsets || !packed)
        {
            insideCells->SetNumberOfValues(grid->GetNumberOfCells());
            test->SelectCells(grid, insideCells);
            for (vtkIdType i = 0; i < grid->GetNumberOfCells(); ++i)
                if (insideCells->GetValue(i) == 1) cellIds.push_back(static_cast<int>(elements[i]));
            return;
        }
        const auto* connectivity = packed->GetPointer(0);
        // Two bits per cell retain the output order while VTK resolves the boundary subset.
        std::vector<unsigned char> state((grid->GetNumberOfCells() + 3) / 4);
        const float* cellBlocks = BlockBounds(grid, xyz, true);
        for (vtkIdType i = 0; i < grid->GetNumberOfCells(); ++i)
        {
            if (cellBlocks && i % BlockSize == 0)
            {
                int block = BoxMask(cellBlocks + 6 * (i / BlockSize), planes, origin);
                if (block >= 0)
                {
                    vtkIdType end = std::min(i + BlockSize, grid->GetNumberOfCells());
                    if (!block) std::fill(state.begin() + i / 4, state.begin() + (end + 3) / 4, 0x55);
                    i = end - 1;
                    continue;
                }
            }
            int type = grid->GetCellType(i);
            int count = offsets->GetValue(i + 1) - offsets->GetValue(i);
            const auto* indices = connectivity + offsets->GetValue(i);
            if (type == VTK_HEXAHEDRON || type == VTK_TETRA || type == VTK_WEDGE || type == VTK_PYRAMID ||
                type == VTK_TRIANGLE || type == VTK_QUAD || type == VTK_LINE)
            {
                unsigned char common = 63;
                unsigned char any = 0;
                for (vtkIdType j = 0; j < count; ++j)
                {
                    common &= outside[indices[j]];
                    any |= outside[indices[j]];
                }
                if (common != 0) continue;
                if (any == 0)
                {
                    state[i / 4] |= 1 << (2 * (i % 4));
                    continue;
                }
            }
            else if (type == VTK_QUADRATIC_HEXAHEDRON || type == VTK_QUADRATIC_TETRA ||
                     type == VTK_QUADRATIC_WEDGE || type == VTK_QUADRATIC_PYRAMID ||
                     type == VTK_QUADRATIC_TRIANGLE || type == VTK_QUADRATIC_QUAD || type == VTK_QUADRATIC_EDGE)
            {
                // Use the same cell bounds as VTK, including midside nodes. Only classify boxes wholly
                // inside or strictly outside. VTK still decides every contact with a plane.
                double bounds[6];
                grid->GetCellBounds(i, bounds);
                int mask = BoxMask(bounds, planes, origin);
                if (mask > 0) continue;
                if (mask == 0)
                {
                    state[i / 4] |= 1 << (2 * (i % 4));
                    continue;
                }
            }
            // Limit temporary connectivity on higher-order meshes or cuts through a large fraction of the grid.
            if (boundary->GetNumberOfCells() >= 16384)
            {
                insideCells->SetNumberOfValues(grid->GetNumberOfCells());
                test->SelectCells(grid, insideCells);
                for (vtkIdType k = 0; k < grid->GetNumberOfCells(); ++k)
                    if (insideCells->GetValue(k) == 1) cellIds.push_back(static_cast<int>(elements[k]));
                return;
            }
            state[i / 4] |= 2 << (2 * (i % 4));
            vtkIdType length;
            const vtkIdType* expanded;
            grid->GetCellPoints(i, length, expanded);
            boundary->InsertNextCell(type, length, expanded);
        }
        if (boundary->GetNumberOfCells() > 0)
        {
            insideCells->SetNumberOfValues(boundary->GetNumberOfCells());
            test->SelectCells(boundary, insideCells);
        }
        vtkIdType candidate = 0;
        for (vtkIdType i = 0; i < grid->GetNumberOfCells(); ++i)
        {
            if (i % 4 == 0 && !state[i / 4])
            {
                i += 3;
                continue;
            }
            int value = (state[i / 4] >> (2 * (i % 4))) & 3;
            if (value == 1 || (value == 2 && insideCells->GetValue(candidate++) == 1))
            {
                if (cellIds.size() < 32768) cellIndices->InsertNextValue(static_cast<int>(i));
                cellIds.push_back(static_cast<int>(elements[i]));
            }
        }
        if (!cellIds.empty() && cellIds.size() <= 32768) fields->AddArray(cellIndices);
    }
}
