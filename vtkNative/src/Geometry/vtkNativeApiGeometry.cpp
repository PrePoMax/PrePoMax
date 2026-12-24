// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
//
// The exported C functions of the geometry area. Each one only checks its arguments, finds its object and forwards,
// inside the guard of vtkNativeGuard.h.
#include "vtkNativeGuard.h"
#include "vtkNativeView.h"
#include "vtkNativeColorSpectrum.h"

#include <vtkCellData.h>
#include <vtkCellArray.h>
#include <vtkIdTypeArray.h>
#include <vtkIdList.h>
#include <vtkPoints.h>
#include <vtkColorTransferFunction.h>

#include <vtkDoubleArray.h>
#include <vtkFloatArray.h>
#include <vtkNew.h>
#include <vtkPointData.h>

#include <algorithm>
#include <array>
#include <cstring>
#include <memory>
#include <set>
#include <vector>

using namespace vtkn;

namespace
{
    // A changed mesh can have the same counts. Compare both connectivity and the element-wise selection ids.
    bool MatchesIds(vtkDataArray* data, const int32_t* ids, int count)
    {
        if (!ids) return !data;
        auto* array = vtkIdTypeArray::SafeDownCast(data);
        return array && array->GetNumberOfValues() == count &&
               (!count || std::equal(ids, ids + count, array->GetPointer(0)));
    }

    vtkSmartPointer<vtkUnstructuredGrid> SectionGrid(vtkUnstructuredGrid* previous, const vtkn_mesh& mesh)
    {
        if (!previous || previous->GetNumberOfPoints() != mesh.point_count ||
            previous->GetNumberOfCells() != mesh.cell_count) return BuildUnstructuredGrid(mesh);
        CheckMesh(mesh, "volume grid");
        auto* nodes = previous->GetPointData()->GetArray(SectionViewNodeIdsName);
        auto* elements = previous->GetCellData()->GetArray(SectionViewElementIdsName);
        if (!MatchesIds(nodes, mesh.point_ids, mesh.point_count) || !MatchesIds(elements, mesh.cell_ids, mesh.cell_count))
            return BuildUnstructuredGrid(mesh);
        vtkNew<vtkIdList> storage;
        const int32_t* cell = mesh.cells;
        for (int i = 0; i < mesh.cell_count; i++)
        {
            vtkIdType size;
            const vtkIdType* ids;
            previous->GetCells()->GetCellAtId(i, size, ids, storage);
            if (size != cell[0] || previous->GetCellType(i) != mesh.cell_types[i] ||
                !std::equal(cell + 1, cell + 1 + size, ids)) return BuildUnstructuredGrid(mesh);
            cell += size + 1;
        }
        // Share immutable cells only. The previous section can still reference its coordinates and scalars.
        auto grid = vtkSmartPointer<vtkUnstructuredGrid>::New();
        grid->CopyStructure(previous);
        vtkNew<vtkPoints> points;
        points->SetDataTypeToDouble();
        points->SetNumberOfPoints(mesh.point_count);
        if (mesh.point_count > 0)
            std::memcpy(points->GetVoidPointer(0), mesh.coordinates, 3 * sizeof(double) * mesh.point_count);
        grid->SetPoints(points);
        if (nodes) grid->GetPointData()->AddArray(nodes);
        if (elements) grid->GetCellData()->AddArray(elements);
        return grid;
    }

    std::set<std::string> ToNameSet(const char* names, const char* argumentName)
    {
        if (names == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, std::string("The argument '") + argumentName +
                                                                        "' must not be null.");
        std::set<std::string> set;
        for (const char* name = names; *name != '\0'; name += std::strlen(name) + 1) set.insert(name);
        return set;
    }

    vtkn_layer ToLayer(int32_t layer)
    {
        Require(layer >= VTKN_LAYER_BASE && layer <= VTKN_LAYER_OVERLAY, "The layer is not one of vtkn_layer.");
        return static_cast<vtkn_layer>(layer);
    }
}

extern "C"
{
    vtkn_status VTKN_CALL vtkn_view_add_part_actor(vtkn_view view, const char* name, const vtkn_part_style* style,
                                                   const vtkn_mesh* geometry, const vtkn_mesh* model_edges,
                                                   const vtkn_mesh* model_edges_to_draw)
    {
        return GuardVtk([&]() {
            Require(style != nullptr, "The argument 'style' must not be null.");
            Require(geometry != nullptr, "The argument 'geometry' must not be null.");
            View::FromHandleOfActors(view)->AddPartActor(ToName(name, "name"), *style, *geometry, model_edges,
                                                 model_edges_to_draw);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_actor(vtkn_view view, const char* name, const char* parent_name,
                                              const vtkn_part_style* style, const vtkn_mesh* geometry,
                                              const vtkn_mesh* model_edges, const vtkn_mesh* model_edges_to_draw)
    {
        return GuardVtk([&]() {
            Require(style != nullptr, "The argument 'style' must not be null.");
            Require(geometry != nullptr, "The argument 'geometry' must not be null.");
            View::FromHandleOfActors(view)->AddActor(ToName(name, "name"), parent_name != nullptr ? parent_name : "", *style,
                                             *geometry, model_edges, model_edges_to_draw);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_update_undeformed(vtkn_view view, const char* sources, int32_t count,
        const vtkn_part_style* styles, const int32_t* sizes, const double* points, int32_t point_count,
        const int32_t* quads, int32_t quad_count, int32_t transform)
    {
        return GuardVtk([&]() {
            Require(sources && count > 0 && point_count >= 0 && quad_count >= 0, "Invalid overlay batch.");
            View* target = View::FromHandleOfActors(view);
            std::vector<std::string> overlays;
            for (int i = 0; i < count; i++, sources += std::strlen(sources) + 1)
            {
                Require(*sources, "Missing overlay source name.");
                std::string name = std::string(sources) + "_undeformed";
                if (!styles)
                {
                    target->RemoveUndeformed(name);
                    continue;
                }
                const auto& style = styles[i];
                Require(sizes && points && style.is_a_part && style.layer == VTKN_LAYER_BASE &&
                        !style.can_have_element_edges && !style.pickable, "Invalid overlay style or data.");
                int nodes = *sizes++;
                int faces = *sizes++;
                Require(nodes > 0 && nodes <= point_count && faces >= 0 && faces <= quad_count &&
                        (!faces || quads), "Invalid overlay sizes.");
                PartActor* source = target->FindActor(sources, VTKN_LAYER_BASE);
                Require(source && source->IsAPart(), "Expected an existing result part.");
                auto overlay = std::make_unique<PartActor>(style, *source, points, nodes, quads, faces);
                target->AddActor(name, std::move(overlay));
                if (transform) overlays.push_back(name);
                points += 3LL * nodes;
                if (faces) quads += 9LL * faces;
                point_count -= nodes;
                quad_count -= faces;
            }
            Require(!point_count && !quad_count, "Unexpected extra overlay data.");
            if (!overlays.empty()) target->ApplyTransforms(&overlays);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_undeformed(vtkn_view view, const char* name, const char* source_name,
                                                   const vtkn_part_style* style, const double* coordinates, int32_t count)
    {
        return GuardVtk([&]() {
            Require(style && style->is_a_part && style->layer == VTKN_LAYER_BASE && !style->can_have_element_edges &&
                    !style->pickable && coordinates && count > 0, "Invalid undeformed overlay.");
            View* target = View::FromHandleOfActors(view);
            PartActor* source = target->FindActor(ToName(source_name, "source_name"), VTKN_LAYER_BASE);
            Require(source && source->IsAPart(), "Expected an existing result part.");
            auto overlay = std::make_unique<PartActor>(*style, *source, coordinates, count);
            target->AddActor(ToName(name, "name"), std::move(overlay));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_build_part(const vtkn_part_style* style, const vtkn_mesh* geometry,
                                          const vtkn_mesh* model_edges, const vtkn_mesh* model_edges_to_draw,
                                          vtkn_built_part* part)
    {
        return GuardVtk([&]() {
            Require(part != nullptr, "The argument 'part' must not be null.");
            *part = nullptr;
            Require(style != nullptr, "The argument 'style' must not be null.");
            Require(geometry != nullptr, "The argument 'geometry' must not be null.");
            Require(style->is_a_part != 0, "Only a part is built apart from the view.");
            std::unique_ptr<PartActor> actor(new PartActor(*style, *geometry, model_edges, model_edges_to_draw));
            actor->SetSourceKey(View::GetPartSourceKey(*style, *geometry, model_edges, model_edges_to_draw));
            *part = reinterpret_cast<vtkn_built_part>(actor.release());
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_take_cleared_part(vtkn_view view, const char* name, const vtkn_part_style* style,
                                                      const vtkn_mesh* geometry, const vtkn_mesh* model_edges,
                                                      const vtkn_mesh* model_edges_to_draw, vtkn_built_part* part)
    {
        return GuardVtk([&]() {
            Require(part != nullptr, "The argument 'part' must not be null.");
            *part = nullptr;
            Require(style != nullptr, "The argument 'style' must not be null.");
            Require(geometry != nullptr, "The argument 'geometry' must not be null.");
            PartActor::SourceKey key = View::GetPartSourceKey(*style, *geometry, model_edges, model_edges_to_draw);
            *part = reinterpret_cast<vtkn_built_part>(View::FromHandle(view)->TakeClearedPart(ToName(name, "name"), key)
                                                          .release());
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_built_part(vtkn_view view, const char* name, const char* parent_name,
                                                   vtkn_built_part part)
    {
        std::unique_ptr<PartActor> actor(reinterpret_cast<PartActor*>(part));
        return GuardVtk([&]() {
            Require(actor != nullptr, "The argument 'part' must not be null.");
            actor->SetParentName(parent_name != nullptr ? parent_name : "");
            PartActor* added = actor.get();
            View::FromHandleOfActors(view)->AddActor(ToName(name, "name"), std::move(actor));
            if (added->HasSourceKey()) added->MarkAsAdded();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_built_part_destroy(vtkn_built_part part)
    {
        return Guard([&]() {
            delete reinterpret_cast<PartActor*>(part);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_visible(vtkn_view view, const char* name, int32_t layer,
                                                      int32_t visible)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->SetActorVisible(ToName(name, "name"), ToLayer(layer), visible != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_color(vtkn_view view, const char* name, int32_t layer,
                                                    const double* rgba)
    {
        return GuardVtk([&]() {
            Require(rgba != nullptr, "The color must not be null.");
            View::FromHandleOfActors(view)->SetActorColor(ToName(name, "name"), ToLayer(layer), rgba);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_rename_actor(vtkn_view view, const char* old_name, const char* new_name)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->RenameActor(ToName(old_name, "old_name"), ToName(new_name, "new_name"));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_highlight_actor(vtkn_view view, const char* name)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->HighlightActor(ToName(name, "name"));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_hide_show_actors(vtkn_view view, const char* names, int32_t visible)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->HideShowActors(ToNameSet(names, "names"), visible != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_camera_adjustment_suspended(vtkn_view view, int32_t suspended)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->SetCameraAdjustmentSuspended(suspended != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_update_result_representation_visibility(vtkn_view view, const char* part_names,
                                                                            int32_t visible, int32_t update)
    {
        return GuardVtk([&]() {
            View* target = View::FromHandleOfGeometry(view);
            target->UpdateResultRepresentationVisibility(ToNameSet(part_names, "part_names"), visible != 0);
            if (update != 0) target->AdjustCameraDistanceAndClipping();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_symbol_actor(vtkn_view view, const char* name, const vtkn_part_style* style,
                                                     const double* points, int32_t point_count, const double* normals,
                                                     int32_t normal_count, const vtkn_symbol_parameters* parameters)
    {
        return GuardVtk([&]() {
            Require(style != nullptr, "The argument 'style' must not be null.");
            Require(parameters != nullptr, "The argument 'parameters' must not be null.");
            View::FromHandleOfActors(view)->AddSymbolActor(ToName(name, "name"), *style, points, point_count, normals,
                                                   normal_count, *parameters);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_glyph_actor(vtkn_view view, const char* name, const char* parent_name,
                                                    const vtkn_part_style* style, const float* coordinates3,
                                                    int32_t point_count, const float* values, const int32_t* lines,
                                                    int32_t line_count, const int32_t* vertices,
                                                    int32_t vertex_count, const vtkn_extreme_nodes* extremes)
    {
        return GuardVtk([&]() {
            Require(style != nullptr, "The argument 'style' must not be null.");
            View::FromHandleOfActors(view)->AddGlyphActor(ToName(name, "name"), parent_name != nullptr ? parent_name : "",
                                                  *style, coordinates3, point_count, values, lines, line_count,
                                                  vertices, vertex_count, extremes);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_caption(vtkn_view view, const char* name, const char* caption,
                                                const double* position3, const double* offset3, int32_t font_size,
                                                int32_t layer, int32_t use_secondary_highlight_color)
    {
        return GuardVtk([&]() {
            Require(caption != nullptr, "The argument 'caption' must not be null.");
            Require(position3 != nullptr, "The argument 'position3' must not be null.");
            View::FromHandleOfActors(view)->AddCaption(ToName(name, "name"), caption, position3, offset3, font_size,
                                               ToLayer(layer), use_secondary_highlight_color != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_labels(vtkn_view view, const char* name, const double* positions3,
                                               int32_t count, const char* labels, const double* color_rgb,
                                               int32_t font_size, int32_t layer)
    {
        return GuardVtk([&]() {
            Require(labels != nullptr, "The argument 'labels' must not be null.");
            Require(color_rgb != nullptr, "The argument 'color_rgb' must not be null.");
            std::vector<std::string> labelList;
            const char* label = labels;
            for (int i = 0; i < count; i++)
            {
                labelList.push_back(label);
                label += std::strlen(label) + 1;
            }
            View::FromHandleOfActors(view)->AddLabels(ToName(name, "name"), positions3, count, labelList, color_rgb, font_size,
                                              ToLayer(layer));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_coordinate_system_symbol(vtkn_view view, const char* name,
                                                                 const double* origin3,
                                                                 const double* axis_directions9, const char* labels,
                                                                 double symbol_size, int32_t layer,
                                                                 int32_t material_axes)
    {
        return GuardVtk([&]() {
            Require(name != nullptr, "The argument 'name' must not be null.");
            Require(origin3 != nullptr, "The argument 'origin3' must not be null.");
            Require(axis_directions9 != nullptr, "The argument 'axis_directions9' must not be null.");
            Require(labels != nullptr, "The argument 'labels' must not be null.");
            double axisDirections[3][3];
            std::array<std::string, 3> labelList;
            const char* label = labels;
            for (int i = 0; i < 3; i++)
            {
                std::copy(axis_directions9 + 3 * i, axis_directions9 + 3 * i + 3, axisDirections[i]);
                labelList[i] = label;
                label += std::strlen(label) + 1;
            }
            View::FromHandleOfActors(view)->AddCoordinateSystemSymbol(name, origin3, axisDirections, labelList,
                                                                      symbol_size, ToLayer(layer), material_axes != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_caption_position(vtkn_view view, const char* name, const double* position3)
    {
        return GuardVtk([&]() {
            Require(position3 != nullptr, "The argument 'position3' must not be null.");
            View::FromHandleOfActors(view)->SetCaptionPosition(ToName(name, "name"), position3);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_points(vtkn_view view, const char* name, int32_t layer,
                                                     const double* coordinates3, int32_t count,
                                                     const double* normals3)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->SetActorPoints(ToName(name, "name"), ToLayer(layer), coordinates3, count,
                                                   normals3);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_part_points(vtkn_view view, const char* name, const double* coordinates3,
                                                    int32_t count, const double* edge_coordinates3, int32_t edge_count)
    {
        return GuardVtk([&]() {
            View* target = View::FromHandleOfGeometry(view);
            std::string partName = ToName(name, "name");
            PartActor* part = target->FindActor(partName, VTKN_LAYER_BASE);
            Require(part != nullptr && part->IsAPart(), "Expected a mesh part.");
            part->SetPartPoints(coordinates3, count, edge_coordinates3, edge_count);
            target->SetVolumeGrid(partName, nullptr);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_result_points(vtkn_view view, const char* name, const double* coordinates3,
                                                      int32_t count, const double* edge_coordinates3, int32_t edge_count,
                                                      int32_t adjust_camera)
    {
        return GuardVtk([&]() {
            View* target = View::FromHandleOfGeometry(view);
            std::string partName = ToName(name, "name");
            PartActor* part = target->FindActor(partName, VTKN_LAYER_BASE);
            Require(part != nullptr && part->IsAPart(), "Expected a result part.");
            part->SetPartPoints(coordinates3, count, edge_coordinates3, edge_count, true);
            target->SetVolumeGrid(partName, nullptr);
            if (adjust_camera) target->AdjustCameraAfterAdd();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_scalars(vtkn_view view, const char* name, const float* values,
                                                      int32_t count, const vtkn_extreme_nodes* extremes)
    {
        return GuardVtk([&]() {
            std::string actorName = ToName(name, "name");
            PartActor* actor = View::FromHandleOfActors(view)->FindActor(actorName, VTKN_LAYER_BASE);
            if (actor == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "There is no actor named " + actorName + ".");
            actor->SetPointScalars(values, count, extremes);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_cell_colors(vtkn_view view, const char* name, int32_t layer,
                                                          const float* values, int32_t count, const double* rgb,
                                                          int32_t rgb_count)
    {
        return GuardVtk([&]() {
            Require(rgb_count == 0 || rgb != nullptr, "The argument 'rgb' must not be null.");
            std::string actorName = ToName(name, "name");
            PartActor* actor = View::FromHandleOfActors(view)->FindActor(actorName, ToLayer(layer));
            if (actor == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "There is no actor named " + actorName + ".");
            actor->SetCellColors(values, count, rgb, rgb_count);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actors_color_contours(vtkn_view view, const char* names,
                                                              int32_t color_contours)
    {
        return GuardVtk([&]() {
            View* target = View::FromHandleOfGeometry(view);
            for (const std::string& name : ToNameSet(names, "names"))
            {
                PartActor* actor = target->FindActor(name, VTKN_LAYER_BASE);
                if (actor != nullptr) actor->SetColorContours(color_contours != 0);
            }
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_color_spectrum_get_colors(const vtkn_color_spectrum* spectrum, const double* positions,
                                                         int32_t count, double* rgb)
    {
        return GuardVtk([&]() {
            Require(spectrum != nullptr, "The argument 'spectrum' must not be null.");
            Require(count >= 0 && (count == 0 || (positions != nullptr && rgb != nullptr)),
                    "The positions and the colors must hold count values.");
            vtkSmartPointer<vtkColorTransferFunction> ctf = CreateColorTransferFunction(*spectrum);
            for (int32_t i = 0; i < count; i++) ctf->GetColor(positions[i], rgb + 3 * i);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_update_scalar_formatting(vtkn_view view, const vtkn_color_spectrum* spectrum,
                                                             int32_t keep_scalar_bar_visible, int32_t use_all_frames,
                                                             double all_frames_min, double all_frames_max)
    {
        return GuardVtk([&]() {
            Require(spectrum != nullptr, "The argument 'spectrum' must not be null.");
            View::FromHandleOfGeometry(view)->UpdateScalarFormatting(*spectrum, keep_scalar_bar_visible != 0,
                                                           use_all_frames != 0, all_frames_min, all_frames_max);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_get_scalar_range(vtkn_view view, double* range2, int32_t* has_range)
    {
        return GuardVtk([&]() {
            Require(range2 != nullptr && has_range != nullptr, "The output arguments must not be null.");
            *has_range = View::FromHandleOfActors(view)->GetScalarRange(range2) ? 1 : 0;
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_section_view_data(vtkn_view view, const char* name, const vtkn_mesh* volume_grid,
                                                          const float* values, int32_t value_count,
                                                          const float* cell_values, int32_t cell_value_count,
                                                          const double* section_color_rgba, int32_t hatch_index,
                                                          int32_t has_volume_cells)
    {
        return GuardVtk([&]() {
            Require(section_color_rgba != nullptr, "The argument 'section_color_rgba' must not be null.");
            std::string actorName = ToName(name, "name");
            PartActor* actor = View::FromHandleOfGeometry(view)->FindActor(actorName, VTKN_LAYER_BASE);
            if (actor == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "There is no actor named " + actorName + ".");
            vtkSmartPointer<vtkUnstructuredGrid> grid;
            if (volume_grid != nullptr)
            {
                grid = SectionGrid(actor->GetSourceVolume(), *volume_grid);
                if (values != nullptr)
                {
                    Require(value_count == volume_grid->point_count, "There must be one value per volume grid point.");
                    vtkNew<vtkFloatArray> scalars;
                    scalars->SetName("scalars");
                    scalars->SetNumberOfValues(value_count);
                    for (int i = 0; i < value_count; i++) scalars->SetValue(i, values[i]);
                    grid->GetPointData()->SetScalars(scalars);
                }
                if (cell_values != nullptr)
                {
                    Require(cell_value_count == volume_grid->cell_count, "There must be one value per volume grid cell.");
                    vtkNew<vtkFloatArray> cellColors;
                    cellColors->SetName(SectionViewCellColorsName);
                    cellColors->SetNumberOfValues(cell_value_count);
                    for (int i = 0; i < cell_value_count; i++) cellColors->SetValue(i, cell_values[i]);
                    grid->GetCellData()->AddArray(cellColors);
                }
            }
            actor->SetSectionViewData(grid, section_color_rgba, hatch_index, has_volume_cells != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_animation_volume(vtkn_view view, const char* name, const vtkn_mesh* mesh,
                                                         const float* coordinates, int32_t point_count, const float* values,
                                                         const double* color, int32_t hatch_index, int32_t has_volume_cells,
                                                         uint64_t* revision)
    {
        return GuardVtk([&]() {
            PartActor* actor = View::FromHandleOfGeometry(view)->FindActor(ToName(name, "name"), VTKN_LAYER_BASE);
            Require(actor && color && revision && point_count > 0, "Invalid animation volume.");
            vtkUnstructuredGrid* previous = actor->GetSourceVolume();
            vtkSmartPointer<vtkUnstructuredGrid> grid;
            if (mesh)
            {
                Require(mesh->point_count == point_count, "Unexpected animation point count.");
                grid = SectionGrid(previous, *mesh);
            }
            else
            {
                // A new points object has a new VTK timestamp, even if the actor name and counts were reused.
                if (!previous || previous->GetNumberOfPoints() != point_count ||
                    previous->GetPoints()->GetMTime() != *revision)
                {
                    *revision = 0;
                    return VTKN_OK;
                }
                Require(coordinates != nullptr, "Missing animation coordinates.");
                grid = vtkSmartPointer<vtkUnstructuredGrid>::New();
                grid->CopyStructure(previous);
                if (auto* nodes = previous->GetPointData()->GetArray(SectionViewNodeIdsName))
                    grid->GetPointData()->AddArray(nodes);
                if (auto* elements = previous->GetCellData()->GetArray(SectionViewElementIdsName))
                    grid->GetCellData()->AddArray(elements);
                vtkNew<vtkDoubleArray> xyz;
                xyz->SetNumberOfComponents(3);
                xyz->SetNumberOfTuples(point_count);
                std::copy_n(coordinates, xyz->GetNumberOfValues(), xyz->GetPointer(0));
                vtkNew<vtkPoints> points;
                points->SetData(xyz);
                grid->SetPoints(points);
            }
            if (values)
            {
                vtkNew<vtkFloatArray> scalars;
                scalars->SetName("scalars");
                scalars->SetNumberOfValues(point_count);
                std::copy_n(values, point_count, scalars->GetPointer(0));
                grid->GetPointData()->SetScalars(scalars);
            }
            actor->SetSectionViewData(grid, color, hatch_index, has_volume_cells != 0);
            *revision = grid->GetPoints()->GetMTime();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_copy_section_view_data(vtkn_view view, const char* name, const char* source,
                                                           const double* section_color_rgba, int32_t hatch_index,
                                                           int32_t has_volume_cells)
    {
        return GuardVtk([&]() {
            View* target = View::FromHandleOfGeometry(view);
            PartActor* actor = target->FindActor(ToName(name, "name"), VTKN_LAYER_BASE);
            PartActor* original = target->FindActor(ToName(source, "source"), VTKN_LAYER_BASE);
            Require(actor && original && original->GetSourceVolume() && section_color_rgba, "Missing section source.");
            actor->SetSectionViewData(original->GetSourceVolume(), section_color_rgba, hatch_index, has_volume_cells != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_create_section_view(vtkn_view view, const vtkn_section_view* section_view)
    {
        return GuardVtk([&]() {
            Require(section_view != nullptr, "The argument 'section_view' must not be null.");
            View::FromHandleOfGeometry(view)->CreateSectionView(*section_view);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_remove_section_view(vtkn_view view)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->RemoveSectionView();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_symmetry(vtkn_view view, int32_t symmetry_plane, const double* point3)
    {
        return GuardVtk([&]() {
            Require(point3 != nullptr, "The argument 'point3' must not be null.");
            View::FromHandleOfGeometry(view)->AddSymmetry(symmetry_plane, point3);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_linear_pattern(vtkn_view view, const double* displacement3,
                                                       int32_t number_of_items)
    {
        return GuardVtk([&]() {
            Require(displacement3 != nullptr, "The argument 'displacement3' must not be null.");
            View::FromHandleOfGeometry(view)->AddLinearPattern(displacement3, number_of_items);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_circular_pattern(vtkn_view view, const double* axis_point3,
                                                         const double* axis_normal3, double angle,
                                                         int32_t number_of_items)
    {
        return GuardVtk([&]() {
            Require(axis_point3 != nullptr && axis_normal3 != nullptr, "The axis must not be null.");
            View::FromHandleOfGeometry(view)->AddCircularPattern(axis_point3, axis_normal3, angle, number_of_items);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_apply_transforms(vtkn_view view)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->ApplyTransforms();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_remove_transformed_actors(vtkn_view view)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->RemoveTransformedActors();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_show_transformed_actors(vtkn_view view, int32_t show)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->ShowTransformedActors(show != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_exploded_view_offsets(vtkn_view view, const char* names,
                                                              const double* offsets3, int32_t count)
    {
        return GuardVtk([&]() {
            Require(names != nullptr && (count == 0 || offsets3 != nullptr), "The names and offsets must not be null.");
            std::map<std::string, std::array<double, 3>> offsets;
            const char* name = names;
            for (int i = 0; i < count && *name != '\0'; i++, name += std::strlen(name) + 1)
                offsets[name] = { offsets3[3 * i], offsets3[3 * i + 1], offsets3[3 * i + 2] };
            View::FromHandleOfGeometry(view)->SetExplodedViewOffsets(offsets);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_animation_frame(vtkn_view view, const char* name, const float* coordinates3,
                                                        int32_t point_count, const float* values, int32_t value_count,
                                                        const vtkn_extreme_nodes* extremes,
                                                        const float* model_edge_coordinates3,
                                                        int32_t model_edge_point_count)
    {
        return GuardVtk([&]() {
            std::string actorName = ToName(name, "name");
            PartActor* actor = View::FromHandleOfGeometry(view)->FindActor(actorName, VTKN_LAYER_BASE);
            if (actor == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "There is no actor named " + actorName + ".");
            actor->AddAnimationFrame(coordinates3, point_count, values, value_count, extremes,
                                     model_edge_coordinates3, model_edge_point_count);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_cache_animation_frame(vtkn_view view, const char* name, const float* coordinates3,
                                                        int32_t point_count, const float* values, int32_t value_count,
                                                        const vtkn_extreme_nodes* extremes,
                                                        const float* model_edge_coordinates3,
                                                        int32_t model_edge_point_count, int32_t slot, int32_t number)
    {
        return GuardVtk([&]() {
            std::string actorName = ToName(name, "name");
            PartActor* actor = View::FromHandleOfGeometry(view)->FindActor(actorName, VTKN_LAYER_BASE);
            if (actor == nullptr) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "There is no actor named " + actorName + ".");
            if (slot < 0 || slot >= 4 || number < 0) throw Error(VTKN_ERROR_INVALID_ARGUMENT, "Invalid frame slot or number.");
            actor->AddAnimationFrame(coordinates3, point_count, values, value_count, extremes,
                                     model_edge_coordinates3, model_edge_point_count, slot, number);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_animation_frame(vtkn_view view, int32_t frame_number)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetAnimationFrame(frame_number);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_blended_animation_frame(vtkn_view view, int32_t frame_number,
                                                                 int32_t next_frame_number, double weight)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetAnimationFrame(frame_number, next_frame_number, weight);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_get_bounds(vtkn_view view, double* bounds6, int32_t* has_bounds)
    {
        return GuardVtk([&]() {
            Require(bounds6 != nullptr && has_bounds != nullptr, "The output arguments must not be null.");
            *has_bounds = View::FromHandleOfActors(view)->GetVisibleBounds(bounds6) ? 1 : 0;
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_render_to_png(vtkn_view view, const char* file_name, int32_t transparent_background,
                                                  int32_t magnification)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->RenderToPng(ToName(file_name, "file_name"), transparent_background != 0,
                                                magnification);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_clear(vtkn_view view, int32_t what)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->Clear(static_cast<vtkn_clear>(what));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_remove_overlay_actors(vtkn_view view, const char* names)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->RemoveOverlayActors(ToNameSet(names, "names"));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_highlight_colors(vtkn_view view, const double* primary_rgb,
                                                         const double* secondary_rgb)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetHighlightColors(primary_rgb, secondary_rgb);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_selection_glow(vtkn_view view, int32_t enabled)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetSelectionGlow(enabled != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_clear_actors(vtkn_view view)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->ClearActors();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_edges_visibility(vtkn_view view, int32_t edges_visibility)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetEdgesVisibility(static_cast<vtkn_edges_visibility>(edges_visibility));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_nodes_visibility(vtkn_view view, int32_t nodes_visible)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetNodesVisibility(nodes_visible != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_lighting(vtkn_view view, double ambient, double diffuse)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetLighting(ambient, diffuse);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_ambient_occlusion(vtkn_view view, int32_t enabled, double relative_radius,
                                                          int32_t kernel_size)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetAmbientOcclusion(enabled != 0, relative_radius, kernel_size);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_actor_batching(vtkn_view view, int32_t enabled)
    {
        return GuardVtk([&]() {
            View::FromHandleOfActors(view)->SetActorBatching(enabled != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_get_actor_batches(vtkn_view view, int32_t* batch_count, int32_t* member_count)
    {
        return GuardVtk([&]() {
            Require(batch_count != nullptr && member_count != nullptr, "The counts must not be null.");
            int batchCount = 0;
            int memberCount = 0;
            View::FromHandle(view)->GetActorBatches(batchCount, memberCount);
            *batch_count = batchCount;
            *member_count = memberCount;
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_set_cleared_actor_reuse(vtkn_view view, int32_t enabled)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->SetClearedActorReuse(enabled != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_get_reused_actor_count(vtkn_view view, int32_t* count)
    {
        return GuardVtk([&]() {
            Require(count != nullptr, "The count must not be null.");
            *count = View::FromHandle(view)->GetReusedActorCount();
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_add_mesh_actor(vtkn_view view, const char* name, const double* points,
                                                   int32_t point_count, const int32_t* cells, int32_t cells_length,
                                                   const uint8_t* cell_types, int32_t cell_count,
                                                   const double* color_rgb, int32_t edges_visible)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->AddMeshActor(ToName(name, "name"), points, point_count, cells, cells_length,
                                                 cell_types, cell_count, color_rgb, edges_visible != 0);
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_remove_actor(vtkn_view view, const char* name)
    {
        return GuardVtk([&]() {
            View::FromHandleOfGeometry(view)->RemoveActor(ToName(name, "name"));
            return VTKN_OK;
        });
    }

    vtkn_status VTKN_CALL vtkn_view_get_actor_names(vtkn_view view, char* buffer, int32_t capacity,
                                                    int32_t* required)
    {
        return GuardVtk([&]() { return CopyOut(View::FromHandleOfActors(view)->GetActorNames(), buffer, capacity, required); });
    }
}
