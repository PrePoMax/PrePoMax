using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("CadKernel")]
[assembly: AssemblyDescription("A .NET wrapper for the C API of cadNative, the OpenCASCADE geometry kernel of PrePoMax.")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("CadKernel")]
[assembly: AssemblyCopyright("Copyright (C) 2016-2026 Matej Borovinšek")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]
[assembly: ComVisible(false)]
[assembly: Guid("7c3b5e2a-41d8-4f6b-9a0e-3d2c8b6f1a47")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
// CadShapeCache of CaeMesh is the one place a shape is read in process, from a qualified text
[assembly: InternalsVisibleTo("CaeMesh")]
