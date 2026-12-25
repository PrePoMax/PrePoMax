// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
//
// The selection layer of vtkControl: the highlights of the mouse selection (the PickBy* hover paths and the
// highlight branch of PickByArea) and of the selected items, drawn by a renderer over the parts. A highlight is
// built from the data the Controller returns, as vtkMaxActor builds it (CreateNodalActor, CreatePolyFromData,
// CreateFromDataByVisualizationSurfaceExtraction), and drawn with the property vtkControl gives it.
#include "vtkNativeView.h"
#include "vtkNativeError.h"

#include <vtkCamera.h>
#include <vtkCellArray.h>
#include <vtkCellData.h>
#include <vtkCellType.h>
#include <vtkDataSetMapper.h>
#include <vtkExtractEdges.h>
#include <vtkIdList.h>
#include <vtkNew.h>
#include <vtkPlaneCollection.h>
#include <vtkPointData.h>
#include <vtkIdTypeArray.h>
#include <vtkIntArray.h>
#include <vtkFieldData.h>
#include <vtkPointSet.h>
#include <vtkPoints.h>
#include <vtkPolyData.h>
#include <vtkPolyDataSilhouette.h>
#include <vtkProperty.h>
#include <vtkTrivialProducer.h>
#include <vtkUnstructuredGridGeometryFilter.h>

#include <algorithm>
#include <cstring>
#include <vector>

namespace vtkn
{
    namespace
    {
        bool IsVolumeCell(int cellType)
        {
            return cellType == VTK_TETRA || cellType == VTK_HEXAHEDRON || cellType == VTK_WEDGE ||
                   cellType == VTK_PYRAMID || cellType == VTK_QUADRATIC_TETRA ||
                   cellType == VTK_QUADRATIC_HEXAHEDRON || cellType == VTK_QUADRATIC_WEDGE ||
                   cellType == VTK_QUADRATIC_PYRAMID;
        }

        vtkSmartPointer<vtkActor> CreateActor(vtkDataSet* data)
        {
            vtkNew<vtkDataSetMapper> mapper;
            mapper->SetInputData(data);
            mapper->ScalarVisibilityOff();
            vtkSmartPointer<vtkActor> actor = vtkSmartPointer<vtkActor>::New();
            actor->SetMapper(mapper);
            actor->PickableOff();
            return actor;
        }

        // VTK 9 lights a line or a point as if it faced the light and the camera, and draws an unlit one in the sum
        // of its ambient and diffuse colors, so the orange highlight of a line came out yellow; VTK 5.8 drew it in
        // about its own color, which an unlit actor with the color as its ambient color only gives
        bool HasOnlyLinesAndPoints(vtkDataSet* data)
        {
            for (vtkIdType i = 0; i < data->GetNumberOfCells(); i++)
            {
                int cellType = data->GetCellType(i);
                if (cellType != VTK_VERTEX && cellType != VTK_POLY_VERTEX && cellType != VTK_LINE &&
                    cellType != VTK_POLY_LINE && cellType != VTK_QUADRATIC_EDGE) return false;
            }
            return true;
        }

        // A vertex on every point a line of the data passes through
        vtkSmartPointer<vtkPolyData> GetLineJoints(vtkDataSet* data)
        {
            vtkSmartPointer<vtkPolyData> joints = vtkSmartPointer<vtkPolyData>::New();
            vtkPointSet* pointSet = vtkPointSet::SafeDownCast(data);
            if (pointSet == nullptr || pointSet->GetPoints() == nullptr) return joints;
            std::vector<bool> onLine(static_cast<size_t>(data->GetNumberOfPoints()), false);
            vtkNew<vtkIdList> pointIds;
            for (vtkIdType i = 0; i < data->GetNumberOfCells(); i++)
            {
                int cellType = data->GetCellType(i);
                if (cellType != VTK_LINE && cellType != VTK_POLY_LINE && cellType != VTK_QUADRATIC_EDGE) continue;
                data->GetCellPoints(i, pointIds);
                for (vtkIdType j = 0; j < pointIds->GetNumberOfIds(); j++) onLine[pointIds->GetId(j)] = true;
            }
            vtkNew<vtkCellArray> vertices;
            for (vtkIdType i = 0; i < static_cast<vtkIdType>(onLine.size()); i++)
                if (onLine[i]) vertices->InsertNextCell(1, &i);
            joints->SetPoints(pointSet->GetPoints());
            joints->SetVerts(vertices);
            return joints;
        }

        // Lines and round points in a flat color
        void FormatUnlitActor(vtkActor* actor, const double* color, double pointSize, double lineWidth)
        {
            vtkProperty* property = actor->GetProperty();
            property->SetColor(color[0], color[1], color[2]);
            property->SetLighting(false);
            property->SetAmbient(1);
            property->SetDiffuse(0);
            property->SetSpecular(0);
            property->SetPointSize(static_cast<float>(pointSize));
            property->SetLineWidth(static_cast<float>(lineWidth));
            property->BackfaceCullingOff();
            property->RenderPointsAsSpheresOn();
            DrawPointsAsFlatRoundDots(actor);
        }

        vtkSmartPointer<vtkActor> CreateUnlitActor(vtkDataSet* data, const double* color, double pointSize,
                                                   double lineWidth)
        {
            vtkSmartPointer<vtkActor> actor = CreateActor(data);
            FormatUnlitActor(actor, color, pointSize, lineWidth);
            return actor;
        }

        // How much wider than the lines and points the halo is, and how close to white its shade of their color
        const double HaloWidth = 2;
        const double HaloWhiteness = 0.65;

        void GetHaloColor(const double* color, double* haloColor)
        {
            for (int i = 0; i < 3; i++) haloColor[i] = color[i] + (1 - color[i]) * HaloWhiteness;
        }
    }

    // The selected lines drawn as the lines of the mouse highlight: with round joints and ends, and with the halo
    // under them, and the selected nodes with a halo in the size the dot itself gave up for it. The added actors are
    // cut by the clipping planes of the lines and follow their visibility. A halo around the silhouette of a symbol would outline the whole symbol as one shape, so its silhouette edges are drawn
    // in the color of the halo instead, which sets off each edge of the symbol
    void View::AddSelectionHalo(PartActor& actor)
    {
        const vtkn_part_style& style = actor.GetStyle();
        if (style.draw_on_geometry || style.keep_own_color) return;
        AddSelectionGlow(actor);
        vtkActor* geometry = actor.GetGeometry();
        vtkMapper* mapper = geometry->GetMapper();
        double color[3];
        geometry->GetProperty()->GetColor(color);
        double haloColor[3];
        GetHaloColor(color, haloColor);
        if (vtkPolyDataSilhouette::SafeDownCast(mapper->GetInputAlgorithm()) != nullptr)
        {
            geometry->GetProperty()->SetColor(haloColor);
            return;
        }
        if (vtkTrivialProducer::SafeDownCast(mapper->GetInputAlgorithm()) == nullptr) return;
        vtkPolyData* polyData = actor.GetPolyData();
        if (polyData == nullptr || polyData->GetNumberOfPolys() > 0 || polyData->GetNumberOfStrips() > 0) return;
        bool onlyLines = polyData->GetNumberOfLines() > 0 && polyData->GetNumberOfVerts() == 0;
        bool onlyNodes = polyData->GetNumberOfVerts() > 0 && polyData->GetNumberOfLines() == 0;
        if (!onlyLines && !onlyNodes) return;
        if (mapper->GetClippingPlanes() == nullptr)
        {
            vtkNew<vtkPlaneCollection> planes;
            mapper->SetClippingPlanes(planes);
        }
        if (onlyNodes)
        {
            double haloPointSize = geometry->GetProperty()->GetPointSize() + PartActor::SelectionNodeHaloSize;
            AddSelectionHaloActor(CreateUnlitActor(polyData, haloColor, haloPointSize, haloPointSize), HaloRenderer,
                                  geometry);
            return;
        }
        double lineWidth = geometry->GetProperty()->GetLineWidth();
        double haloLineWidth = lineWidth + HaloWidth;
        vtkSmartPointer<vtkPolyData> lineJoints = GetLineJoints(polyData);
        AddSelectionHaloActor(CreateUnlitActor(polyData, haloColor, haloLineWidth, haloLineWidth), HaloRenderer,
                              geometry);
        if (lineJoints->GetNumberOfVerts() == 0) return;
        AddSelectionHaloActor(CreateUnlitActor(lineJoints, haloColor, haloLineWidth, haloLineWidth), HaloRenderer,
                              geometry);
        AddSelectionHaloActor(CreateUnlitActor(lineJoints, color, lineWidth, lineWidth), GetLayerRenderer(actor),
                              geometry);
    }

    // A selected item that is small on the screen glows in the highlight color it is drawn in, the primary or the
    // secondary one. Points and symbols keep their size on the screen, so they do not glow. A selected part glows
    // when it is small as a whole, by its edges or by its silhouette
    void View::AddSelectionGlow(PartActor& actor)
    {
        vtkActor* geometry = actor.GetGeometry();
        bool wholeOnly = actor.IsPartHighlight();
        if (!SelectionGlowEnabled || actor.IsSymbol()) return;
        if (!wholeOnly && vtkTrivialProducer::SafeDownCast(geometry->GetMapper()->GetInputAlgorithm()) == nullptr) return;
        vtkPolyData* polyData = actor.GetPolyData();
        if (polyData == nullptr || polyData->GetNumberOfCells() == polyData->GetNumberOfVerts()) return;
        if (actor.GetStyle().use_secondary_highlight_color)
            SecondarySelectionGlow->Add(polyData, geometry, Highlight.Secondary, wholeOnly);
        else SelectionGlow->Add(polyData, geometry, Highlight.Primary, wholeOnly);
    }

    void View::AddSelectionHaloActor(vtkActor* halo, vtkRenderer* renderer, vtkActor* source)
    {
        halo->PickableOff();
        halo->GetMapper()->SetClippingPlanes(source->GetMapper()->GetClippingPlanes());
        halo->SetPosition(source->GetPosition());
        halo->SetOrientation(source->GetOrientation());
        halo->SetScale(source->GetScale());
        halo->SetUserTransform(source->GetUserTransform());
        halo->SetVisibility(source->GetVisibility());
        renderer->AddActor(halo);
        SelectionHalos.push_back({ halo, renderer, source });
    }

    void View::ClearSelectionHalos()
    {
        for (const SelectionHaloEntry& entry : SelectionHalos) entry.Renderer->RemoveActor(entry.Actor);
        SelectionHalos.clear();
        if (SelectionGlow == nullptr) return;
        SelectionGlow->Clear();
        SecondarySelectionGlow->Clear();
    }

    // Before the halo layer is drawn, the halos of the selected lines take the visibility and the position of their
    // lines
    void View::OnHaloRendererStart(vtkObject*, unsigned long, void* clientData, void*)
    {
        View* view = static_cast<View*>(clientData);
        for (const SelectionHaloEntry& entry : view->SelectionHalos)
        {
            if (entry.Actor->GetVisibility() != entry.Source->GetVisibility())
                entry.Actor->SetVisibility(entry.Source->GetVisibility());
            entry.Actor->SetPosition(entry.Source->GetPosition());
        }
    }

    // The selection renderer of vtkControl, the layer between the overlay and the widgets (InitializeGeometry), and
    // over it the layer of the mouse highlight; on the geometry the base layer, where the parts hide it
    vtkRenderer* View::GetHighlightRenderer(const vtkn_highlight_style& style)
    {
        if (style.on_geometry) return Renderer;
        return style.current != 0 ? MouseHighlightRenderer : SelectionRenderer;
    }

    // ApplySelectionFormattingToActor and the property the PickBy* paths set, as the caller computed them
    void View::AddHighlightActor(vtkActor* actor, const vtkn_highlight_style& style)
    {
        vtkProperty* property = actor->GetProperty();
        property->SetColor(style.color[0], style.color[1], style.color[2]);
        property->SetAmbient(style.ambient);
        property->SetDiffuse(style.diffuse);
        property->SetSpecular(style.specular);
        property->SetPointSize(static_cast<float>(style.point_size));
        property->SetLineWidth(static_cast<float>(style.line_width));
        property->SetOpacity(1);
        property->BackfaceCullingOff();
        vtkDataSet* data = actor->GetMapper()->GetInput();
        bool linesAndPoints = HasOnlyLinesAndPoints(data);
        if (linesAndPoints)
        {
            property->SetLighting(false);
            property->SetAmbient(1);
            property->SetDiffuse(0);
            property->SetSpecular(0);
        }
        vtkRenderer* renderer = GetHighlightRenderer(style);
        if (!linesAndPoints || style.on_geometry)
        {
            renderer->AddActor(actor);
            Highlights.push_back({ actor, renderer, style.current != 0 });
            return;
        }
        // Round points, and a round dot as wide as the lines on every point of a line, which closes the corners
        // of thick lines and rounds their ends
        property->RenderPointsAsSpheresOn();
        DrawPointsAsFlatRoundDots(actor);
        renderer->AddActor(actor);
        Highlights.push_back({ actor, renderer, style.current != 0 });
        vtkSmartPointer<vtkPolyData> lineJoints = GetLineJoints(data);
        if (lineJoints->GetNumberOfVerts() > 0)
        {
            vtkSmartPointer<vtkActor> joints = CreateUnlitActor(lineJoints, style.color, style.line_width,
                                                                style.line_width);
            renderer->AddActor(joints);
            Highlights.push_back({ joints, renderer, style.current != 0 });
        }
        if (style.current != 0) AddHighlightHalo(data, lineJoints, style);
    }

    // The lines and points of the mouse highlight wider in a pale shade of its color, on the layer under it and over
    // the selection, which sets them off from faces and selected items of any color
    void View::AddHighlightHalo(vtkDataSet* data, vtkPolyData* lineJoints, const vtkn_highlight_style& style)
    {
        double color[3];
        GetHaloColor(style.color, color);
        double lineWidth = style.line_width + HaloWidth;
        vtkSmartPointer<vtkActor> halo = CreateUnlitActor(data, color, style.point_size + HaloWidth, lineWidth);
        MouseHighlightHaloRenderer->AddActor(halo);
        Highlights.push_back({ halo, MouseHighlightHaloRenderer.GetPointer(), true });
        if (lineJoints->GetNumberOfVerts() == 0) return;
        vtkSmartPointer<vtkActor> joints = CreateUnlitActor(lineJoints, color, lineWidth, lineWidth);
        MouseHighlightHaloRenderer->AddActor(joints);
        Highlights.push_back({ joints, MouseHighlightHaloRenderer.GetPointer(), true });
    }

    // A different query may have run since the pick. Validate the entire ordered label list before reuse.
    static const int* PreviewIndices(vtkUnstructuredGrid* grid, const char* key, const vtkIdType* labels,
                                     const int32_t* ids, int count)
    {
        auto indices = vtkIntArray::SafeDownCast(grid->GetFieldData()->GetArray(key));
        if (!indices || indices->GetNumberOfValues() != count) return nullptr;
        const int* local = indices->GetPointer(0);
        for (int i = 0; i < count; ++i)
            if (labels[local[i]] != ids[i]) return nullptr;
        return local;
    }

    // A partial element box previews only cells with every node inside. The two label lists are in
    // volume grid order. Compact points in first-use order just as GetSetNodesAndCells does.
    bool View::HighlightGridElements(const std::string& name, const int32_t* nodes, int nodeCount, const int32_t* cells,
                                     int cellCount, const vtkn_highlight_style& style)
    {
        auto found = VolumeGrids.find(name);
        if (found == VolumeGrids.end()) return false;
        vtkUnstructuredGrid* source = found->second;
        if (nodeCount == 0 || cellCount == 0) return true;
        auto labels = vtkIdTypeArray::SafeDownCast(source->GetPointData()->GetGlobalIds())->GetPointer(0);
        auto elements = vtkIdTypeArray::SafeDownCast(source->GetCellData()->GetGlobalIds())->GetPointer(0);
        // Grid indices arrive in increasing order. Allocate compact slots only for touched pages.
        const vtkIdType pageSize = 64;
        vtkIdType total = source->GetNumberOfPoints();
        bool sparse = nodeCount < total / 8;
        std::vector<int> pages(sparse ? (total + pageSize - 1) / pageSize : 0, -1);
        std::vector<int> local(sparse ? 0 : total, -1);
        auto slot = [&](vtkIdType index)
        {
            if (!sparse) return index;
            int start = pages[index / pageSize];
            return start < 0 ? vtkIdType(-1) : start + index % pageSize;
        };
        int next = 0;
        auto selectedNodes = PreviewIndices(source, "PreviewNodes", labels, nodes, nodeCount);
        for (vtkIdType i = 0; i < source->GetNumberOfPoints() && next < nodeCount; ++i)
        {
            if (selectedNodes) i = selectedNodes[next];
            if (labels[i] != nodes[next]) continue;
            if (sparse && pages[i / pageSize] < 0)
            {
                pages[i / pageSize] = static_cast<int>(local.size());
                local.resize(local.size() + pageSize, -1);
            }
            local[slot(i)] = -2;
            ++next;
        }
        if (next != nodeCount) return false;
        vtkNew<vtkPoints> points;
        points->Allocate(nodeCount);
        vtkNew<vtkUnstructuredGrid> grid;
        grid->Allocate(cellCount);
        grid->SetPoints(points);
        bool volume = false;
        next = 0;
        auto selectedCells = PreviewIndices(source, "PreviewCells", elements, cells, cellCount);
        for (vtkIdType i = 0; i < source->GetNumberOfCells() && next < cellCount; ++i)
        {
            if (selectedCells) i = selectedCells[next];
            if (elements[i] != cells[next]) continue;
            ++next;
            vtkIdType count;
            const vtkIdType* indices;
            source->GetCellPoints(i, count, indices);
            vtkIdType compact[27];
            if (count > 27) return false;
            vtkIdType j = 0;
            while (j < count)
            {
                vtkIdType position = slot(indices[j]);
                if (position < 0 || local[position] == -1) break;
                ++j;
            }
            if (j != count) continue;
            for (j = 0; j < count; ++j)
            {
                int& index = local[slot(indices[j])];
                if (index == -2) index = static_cast<int>(points->InsertNextPoint(source->GetPoint(indices[j])));
                compact[j] = index;
            }
            int type = source->GetCellType(i);
            volume |= IsVolumeCell(type);
            grid->InsertNextCell(type, count, compact);
        }
        if (next != cellCount) return false;
        if (grid->GetNumberOfCells() == 0) return true;
        if (volume)
        {
            vtkNew<vtkUnstructuredGridGeometryFilter> filter;
            filter->SetInputData(grid);
            filter->Update();
            AddHighlightActor(CreateActor(filter->GetOutput()), style);
        }
        else AddHighlightActor(CreateActor(grid), style);
        UpdateMouseHighlightLayersDraw();
        return true;
    }

    bool View::HighlightGridNodes(const std::string& name, const int32_t* ids, int count, const vtkn_highlight_style& style)
    {
        auto found = VolumeGrids.find(name);
        if (found == VolumeGrids.end()) return false;
        vtkUnstructuredGrid* source = found->second;
        if (count > source->GetNumberOfPoints()) return false;
        auto labels = vtkIdTypeArray::SafeDownCast(source->GetPointData()->GetGlobalIds())->GetPointer(0);
        bool reusable = style.current && style.points && !style.on_geometry && count <= 16384;
        bool reuse = reusable && HoverPoint && HoverPoint->GetNumberOfPoints() == count &&
                     !HoverPointActors.empty() && !MouseHighlightRenderer->HasViewProp(HoverPointActors.front().Actor) &&
                     std::memcmp(&HoverPointStyle, &style, sizeof(style)) == 0;
        vtkSmartPointer<vtkPoints> points = reuse ? HoverPoint : vtkSmartPointer<vtkPoints>::New();
        points->SetNumberOfPoints(count);
        vtkIdType next = 0;
        auto selectedNodes = PreviewIndices(source, "PreviewNodes", labels, ids, count);
        for (vtkIdType i = 0; i < source->GetNumberOfPoints() && next < count; ++i)
        {
            if (selectedNodes) i = selectedNodes[next];
            if (labels[i] == ids[next]) points->SetPoint(next++, source->GetPoint(i));
        }
        if (next != count) return false;
        if (reuse)
        {
            points->Modified();
            for (const auto& entry : HoverPointActors)
            {
                entry.Renderer->AddActor(entry.Actor);
                Highlights.push_back(entry);
            }
            UpdateMouseHighlightLayersDraw();
            return true;
        }
        vtkNew<vtkUnstructuredGrid> grid;
        grid->SetPoints(points);
        grid->Allocate(count);
        for (vtkIdType i = 0; i < count; ++i) grid->InsertNextCell(VTK_VERTEX, 1, &i);
        size_t first = Highlights.size();
        AddHighlightActor(CreateActor(grid), style);
        if (reusable)
        {
            HoverPoint = points;
            HoverPointStyle = style;
            HoverPointActors.assign(Highlights.begin() + first, Highlights.end());
        }
        UpdateMouseHighlightLayersDraw();
        return true;
    }

    void View::AddHighlight(const vtkn_mesh& mesh, const vtkn_highlight_style& style)
    {
        CheckMesh(mesh, "highlight");
        // Retain one element or outline. Its topology and style must match and its actors must be idle.
        bool single = style.current && !style.points && !style.element_edges && !style.on_geometry &&
                      mesh.cell_count == 1 && mesh.point_count <= 8 && IsVolumeCell(mesh.cell_types[0]) &&
                      mesh.cells_length == mesh.point_count + 1;
        bool outline = style.current && !style.points && !style.element_edges && !style.on_geometry &&
                       mesh.cell_count > 0 && mesh.cell_count <= 4096 && mesh.point_count <= 8192 &&
                       (mesh.cell_types[0] == VTK_LINE || mesh.cell_types[0] == VTK_QUADRATIC_EDGE) &&
                       std::all_of(mesh.cell_types, mesh.cell_types + mesh.cell_count,
                                   [&](int type) { return type == mesh.cell_types[0]; });
        if ((single || outline) && HoverCellPoints && HoverCellPoints->GetNumberOfPoints() == mesh.point_count &&
            HoverCellType == mesh.cell_types[0] &&
            HoverConnectivity.size() == static_cast<size_t>(mesh.cells_length + mesh.point_count) &&
            std::equal(mesh.cells, mesh.cells + mesh.cells_length, HoverConnectivity.begin()) &&
            std::memcmp(&HoverCellStyle, &style, sizeof(style)) == 0 &&
            !HoverCellActors.empty() && !HoverCellActors.front().Renderer->HasViewProp(HoverCellActors.front().Actor))
        {
            for (int i = 0; i < mesh.point_count; ++i)
                HoverCellPoints->SetPoint(i, mesh.coordinates + 3 * HoverConnectivity[mesh.cells_length + i]);
            HoverCellPoints->Modified();
            for (const auto& entry : HoverCellActors)
            {
                entry.Renderer->AddActor(entry.Actor);
                Highlights.push_back(entry);
            }
            UpdateMouseHighlightLayersDraw();
            return;
        }
        bool marker = style.current && style.points && !style.on_geometry && mesh.point_count == 1;
        if (marker && HoverPoint && HoverPoint->GetNumberOfPoints() == 1 && !HoverPointActors.empty() &&
            !MouseHighlightRenderer->HasViewProp(HoverPointActors.front().Actor) &&
            std::memcmp(&HoverPointStyle, &style, sizeof(style)) == 0)
        {
            HoverPoint->SetPoint(0, mesh.coordinates);
            HoverPoint->Modified();
            for (const auto& entry : HoverPointActors)
            {
                entry.Renderer->AddActor(entry.Actor);
                Highlights.push_back(entry);
            }
            UpdateMouseHighlightLayersDraw();
            return;
        }
        vtkNew<vtkPoints> points;
        points->SetNumberOfPoints(mesh.point_count);
        for (int i = 0; i < mesh.point_count; i++) points->SetPoint(i, mesh.coordinates + 3 * i);
        vtkNew<vtkUnstructuredGrid> grid;
        grid->SetPoints(points);
        bool hasVolumeCells = false;
        if (style.points || mesh.cell_count == 0)
        {
            // CreateNodalActor: a vertex per node
            grid->Allocate(mesh.point_count);
            for (vtkIdType i = 0; i < mesh.point_count; i++) grid->InsertNextCell(VTK_VERTEX, 1, &i);
        }
        else
        {
            grid->Allocate(mesh.cell_count);
            std::vector<vtkIdType> ids;
            for (int i = 0, cell = 0; i < mesh.cells_length; cell++)
            {
                int count = mesh.cells[i];
                ids.assign(mesh.cells + i + 1, mesh.cells + i + 1 + count);
                grid->InsertNextCell(mesh.cell_types[cell], count, ids.data());
                hasVolumeCells = hasVolumeCells || IsVolumeCell(mesh.cell_types[cell]);
                i += count + 1;
            }
        }
        // The visualization surface of volume cells: their outer faces
        vtkSmartPointer<vtkDataSet> surface = grid.GetPointer();
        if (hasVolumeCells)
        {
            vtkNew<vtkUnstructuredGridGeometryFilter> filter;
            filter->SetInputData(grid);
            if (single)
            {
                filter->PassThroughPointIdsOn();
            }
            filter->Update();
            surface = filter->GetOutput();
        }
        vtkSmartPointer<vtkActor> actor = CreateActor(surface);
        size_t first = Highlights.size();
        AddHighlightActor(actor, style);
        if (outline)
        {
            HoverConnectivity.assign(mesh.cells, mesh.cells + mesh.cells_length);
            for (int i = 0; i < mesh.point_count; ++i) HoverConnectivity.push_back(i);
            HoverCellPoints = points;
            HoverCellType = mesh.cell_types[0];
            HoverCellStyle = style;
            HoverCellActors.assign(Highlights.begin() + first, Highlights.end());
        }
        else if (single && surface->GetNumberOfPoints() == mesh.point_count)
        {
            auto original = surface->GetPointData()->GetArray("vtkOriginalPointIds");
            if (original && original->GetNumberOfTuples() == mesh.point_count)
            {
                HoverConnectivity.assign(mesh.cells, mesh.cells + mesh.cells_length);
                for (int i = 0; i < mesh.point_count; ++i)
                    HoverConnectivity.push_back(static_cast<int>(original->GetTuple1(i)));
                HoverCellPoints = vtkPointSet::SafeDownCast(surface)->GetPoints();
                HoverCellType = mesh.cell_types[0];
                HoverCellStyle = style;
                HoverCellActors.assign(Highlights.begin() + first, Highlights.end());
            }
        }
        if (marker)
        {
            HoverPoint = points;
            HoverPointStyle = style;
            HoverPointActors.assign(Highlights.begin() + first, Highlights.end());
        }
        // The element edges keep the look of the part's element edges and are drawn on the same layer
        if (style.element_edges && !style.points)
        {
            vtkNew<vtkExtractEdges> edges;
            edges->SetInputData(surface);
            edges->Update();
            vtkSmartPointer<vtkActor> edgesActor = CreateActor(edges->GetOutput());
            vtkProperty* property = edgesActor->GetProperty();
            property->SetColor(0, 0, 0);
            property->SetLighting(false);
            property->SetLineWidth(1);
            vtkRenderer* renderer = GetHighlightRenderer(style);
            renderer->AddActor(edgesActor);
            Highlights.push_back({ edgesActor, renderer, style.current != 0 });
        }
        UpdateMouseHighlightLayersDraw();
    }

    // GetHighlightActorFromActorName: a copy of the part's model edges, or its silhouette from the current camera
    void View::AddPartHighlight(const std::string& name, const vtkn_highlight_style& style)
    {
        auto found = Parts.find(name);
        if (found == Parts.end()) throw Error(VTKN_ERROR_NOT_FOUND, "No part is named '" + name + "'.");
        PartActor* part = found->second.get();
        vtkDataSet* modelEdges = part->GetModelEdges() != nullptr ? part->GetModelEdges()->GetMapper()->GetInput()
                                                                  : nullptr;
        vtkSmartPointer<vtkActor> actor;
        if (modelEdges != nullptr && modelEdges->GetNumberOfPoints() > 0) actor = CreateActor(modelEdges);
        else
        {
            vtkPolyData* surface = vtkPolyData::SafeDownCast(part->GetGeometry()->GetMapper()->GetInput());
            Require(surface != nullptr, "The part has no surface.");
            vtkNew<vtkPolyDataSilhouette> silhouette;
            silhouette->SetInputData(surface);
            silhouette->SetCamera(Renderer->GetActiveCamera());
            silhouette->SetDirectionToCameraVector();
            silhouette->SetBorderEdges(1);
            silhouette->SetEnableFeatureAngle(1);
            silhouette->SetFeatureAngle(30);
            silhouette->Update();
            vtkNew<vtkPolyData> copy;
            copy->DeepCopy(silhouette->GetOutput());
            actor = CreateActor(copy);
        }
        AddHighlightActor(actor, style);
        UpdateMouseHighlightLayersDraw();
    }

    void View::ClearHighlights(bool currentOnly)
    {
        auto removed = std::remove_if(Highlights.begin(), Highlights.end(), [currentOnly](const HighlightEntry& highlight) {
            if (currentOnly && !highlight.Current) return false;
            highlight.Renderer->RemoveActor(highlight.Actor);
            return true;
        });
        Highlights.erase(removed, Highlights.end());
        UpdateMouseHighlightLayersDraw();
    }

    // The layers of the mouse highlight are drawn only while they hold a highlight, so that without one they cost
    // no depth clear and no pass of their own
    void View::UpdateMouseHighlightLayersDraw()
    {
        for (vtkRenderer* renderer : { MouseHighlightHaloRenderer.GetPointer(), MouseHighlightRenderer.GetPointer() })
            renderer->SetDraw(renderer->GetViewProps()->GetNumberOfItems() > 0 ? 1 : 0);
    }
}
