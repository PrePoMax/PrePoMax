// PrePoMax - Copyright (C) 2016-2026 Matej Borovinsek
//
// VTK 9.7 asks the driver for an OpenGL 3.2 core context and, on a driver without one, such as the Microsoft GDI
// renderer of a remote desktop or a virtual machine, crashes in the driver instead of reporting it. The same
// contexts are created here first with plain WGL in a hidden window, and a crash of the driver is caught as an
// answer: no support.
#include "vtkNativeOpenGL.h"

#include <windows.h>
#include <GL/gl.h>

#include <cstdio>
#include <mutex>

namespace
{
    const int WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
    const int WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
    const int WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
    const int WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x00000001;
    const wchar_t* WindowClassName = L"vtkNativeOpenGLCheck";

    typedef HGLRC(WINAPI* CreateContextAttribsFunction)(HDC, HGLRC, const int*);

    enum class ProbeResult
    {
        Supported,
        NoPixelFormat,
        NoContext,
        NoCoreContext,
        TooOld,
        Crashed
    };

    // Plain character arrays only: the probe runs inside a structured exception handler, which allows no object
    // that needs unwinding
    struct ProbeText
    {
        char Vendor[256];
        char Renderer[256];
        char Version[256];
        unsigned long ExceptionCode;
    };

    void CopyGlString(GLenum name, char* target, size_t capacity)
    {
        const char* text = reinterpret_cast<const char*>(glGetString(name));
        if (text == nullptr) text = "";
        strncpy_s(target, capacity, text, _TRUNCATE);
    }

    void CopyGlStrings(ProbeText* text)
    {
        CopyGlString(GL_VENDOR, text->Vendor, sizeof(text->Vendor));
        CopyGlString(GL_RENDERER, text->Renderer, sizeof(text->Renderer));
        CopyGlString(GL_VERSION, text->Version, sizeof(text->Version));
    }

    ProbeResult ProbeContexts(HDC deviceContext, ProbeText* text)
    {
        PIXELFORMATDESCRIPTOR descriptor = {};
        descriptor.nSize = sizeof(descriptor);
        descriptor.nVersion = 1;
        descriptor.dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER;
        descriptor.iPixelType = PFD_TYPE_RGBA;
        descriptor.cColorBits = 32;
        descriptor.cDepthBits = 24;
        descriptor.cStencilBits = 8;
        descriptor.iLayerType = PFD_MAIN_PLANE;
        int format = ChoosePixelFormat(deviceContext, &descriptor);
        if (format == 0 || !SetPixelFormat(deviceContext, format, &descriptor)) return ProbeResult::NoPixelFormat;
        //
        HGLRC legacyContext = wglCreateContext(deviceContext);
        if (legacyContext == nullptr) return ProbeResult::NoContext;
        wglMakeCurrent(deviceContext, legacyContext);
        CopyGlStrings(text);
        CreateContextAttribsFunction createContextAttribs =
            reinterpret_cast<CreateContextAttribsFunction>(wglGetProcAddress("wglCreateContextAttribsARB"));
        HGLRC coreContext = nullptr;
        if (createContextAttribs != nullptr)
        {
            const int attributes[] = { WGL_CONTEXT_MAJOR_VERSION_ARB, 3, WGL_CONTEXT_MINOR_VERSION_ARB, 2,
                                       WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_CORE_PROFILE_BIT_ARB, 0 };
            coreContext = createContextAttribs(deviceContext, nullptr, attributes);
        }
        wglMakeCurrent(nullptr, nullptr);
        wglDeleteContext(legacyContext);
        if (coreContext == nullptr) return ProbeResult::NoCoreContext;
        //
        wglMakeCurrent(deviceContext, coreContext);
        CopyGlStrings(text);
        wglMakeCurrent(nullptr, nullptr);
        wglDeleteContext(coreContext);
        //
        int major = 0;
        int minor = 0;
        if (sscanf_s(text->Version, "%d.%d", &major, &minor) != 2) return ProbeResult::TooOld;
        return major > 3 || (major == 3 && minor >= 2) ? ProbeResult::Supported : ProbeResult::TooOld;
    }

    ProbeResult ProbeContextsGuarded(HDC deviceContext, ProbeText* text)
    {
        __try
        {
            return ProbeContexts(deviceContext, text);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            text->ExceptionCode = GetExceptionCode();
            return ProbeResult::Crashed;
        }
    }

    std::string DescribeDriver(const ProbeText& text)
    {
        if (text.Version[0] == 0) return "an unknown OpenGL driver";
        return std::string("OpenGL ") + text.Version + " (" + text.Vendor + ", " + text.Renderer + ")";
    }

    vtkn::OpenGLSupport Probe()
    {
        vtkn::OpenGLSupport support;
        HINSTANCE instance = GetModuleHandleW(nullptr);
        WNDCLASSEXW windowClass = {};
        windowClass.cbSize = sizeof(windowClass);
        windowClass.style = CS_OWNDC;
        windowClass.lpfnWndProc = DefWindowProcW;
        windowClass.hInstance = instance;
        windowClass.lpszClassName = WindowClassName;
        if (RegisterClassExW(&windowClass) == 0 && GetLastError() != ERROR_CLASS_ALREADY_EXISTS)
        {
            support.Description = "The test window of the OpenGL check could not be registered.";
            return support;
        }
        HWND window = CreateWindowExW(0, WindowClassName, L"", WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN |
                                      WS_CLIPSIBLINGS, 0, 0, 16, 16, nullptr, nullptr, instance, nullptr);
        if (window == nullptr)
        {
            support.Description = "The test window of the OpenGL check could not be created.";
            return support;
        }
        HDC deviceContext = GetDC(window);
        ProbeText text = {};
        ProbeResult result = ProbeContextsGuarded(deviceContext, &text);
        ReleaseDC(window, deviceContext);
        DestroyWindow(window);
        //
        switch (result)
        {
            case ProbeResult::Supported:
                support.Supported = true;
                support.Description = DescribeDriver(text);
                break;
            case ProbeResult::NoPixelFormat:
                support.Description = "The graphics driver offers no OpenGL pixel format for a window.";
                break;
            case ProbeResult::NoContext:
                support.Description = "The graphics driver could not create an OpenGL context.";
                break;
            case ProbeResult::NoCoreContext:
                support.Description = "The graphics driver offers only " + DescribeDriver(text) +
                                      " and could not create an OpenGL 3.2 core context.";
                break;
            case ProbeResult::TooOld:
                support.Description = "The graphics driver offers only " + DescribeDriver(text) + ".";
                break;
            case ProbeResult::Crashed:
            {
                char code[16];
                sprintf_s(code, "0x%08lX", text.ExceptionCode);
                support.Description = std::string("The graphics driver crashed with the exception ") + code +
                                      " while it created an OpenGL context for " + DescribeDriver(text) + ".";
                break;
            }
        }
        return support;
    }
}

namespace vtkn
{
    const OpenGLSupport& CheckOpenGL()
    {
        static std::once_flag once;
        static OpenGLSupport support;
        std::call_once(once, []() { support = Probe(); });
        return support;
    }
}
