// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
//
// The thin lines of the widgets. VTK 9 maps a whole display coordinate onto the border between two pixels, so with
// multisampling a one pixel line drawn there covers two rows at half intensity and comes out gray; VTK 5.8 drew it into
// one row. Moved by half a pixel, the line covers the row it was meant for. A line of an even width covers whole rows
// on both sides of the border between two pixels, so it is not moved.
#pragma once

#include <vtkAlgorithmOutput.h>
#include <vtkNew.h>
#include <vtkPolyData.h>
#include <vtkPolyDataMapper2D.h>
#include <vtkProperty2D.h>
#include <vtkSmartPointer.h>
#include <vtkTransform.h>
#include <vtkTransformFilter.h>

#include <algorithm>
#include <cmath>

namespace vtkn
{
    inline vtkSmartPointer<vtkTransform> SetPixelCenteredInput(vtkPolyDataMapper2D* mapper, vtkPolyData* polyData)
    {
        vtkSmartPointer<vtkTransform> transform = vtkSmartPointer<vtkTransform>::New();
        transform->Translate(0.5, 0.5, 0);
        vtkNew<vtkTransformFilter> filter;
        filter->SetInputData(polyData);
        filter->SetTransform(transform);
        mapper->SetInputConnection(filter->GetOutputPort());
        return transform;
    }

    // The distance from a whole display coordinate to the center line of a sharp line of the width
    inline double GetPixelLineOffset(int lineWidth)
    {
        return lineWidth % 2 == 1 ? 0.5 : 0;
    }

    // A width of the widgets, given in pixels at 96 DPI, in whole display pixels
    inline int GetScaledLineWidth(double lineWidth, double pixelScale)
    {
        return std::max(1, static_cast<int>(std::round(lineWidth * pixelScale)));
    }

    inline void SetPixelCenteredLineWidth(vtkTransform* transform, vtkProperty2D* property, int lineWidth)
    {
        property->SetLineWidth(static_cast<float>(lineWidth));
        double offset = GetPixelLineOffset(lineWidth);
        transform->Identity();
        transform->Translate(offset, offset, 0);
    }
}
