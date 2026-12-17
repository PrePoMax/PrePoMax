GmshCommon

A C# wrapper of the Gmsh C API (include\gmshc.h of the Gmsh SDK), called through P/Invoke. GmshNativeMethods.cs
declares the C functions the wrapper uses, in the order of gmshc.h; the classes Gmsh, Gmsh.Option, Gmsh.Model, ...
keep the names, the overloads and the argument types of the C++/CLI wrapper they replace. An argument the C API
needs and a method leaves out is passed with the default value the C++ API of the SDK gives it (include\gmsh.h).

gmsh-4.13.dll is loaded by its full path from the folder of GmshCommon.dll (GmshNativeLibrary.cs). The build of
PrePoMax copies it from ThirdParty into lib\, beside GmshCommon.dll and GmshCaller.exe. Strings go to Gmsh as UTF-8,
which is what it expects for file names; the arrays Gmsh returns are copied and released with gmshFree.

How to change the Gmsh version

1.) Download the Gmsh SDK and extract it to ..\ThirdParty\gmsh-#.#.#-Windows64-sdk (the bin folder is not needed).
2.) In GmshNativeMethods.cs change LibraryName to the name of the new DLL, gmsh-#.#.dll.
3.) In the PostBuildEvent of ..\PrePoMax\PrePoMax.csproj change the line that copies the DLL into lib\.
4.) Compare the declarations of GmshNativeMethods.cs with the new include\gmshc.h and the default values the
    wrapper passes with the new include\gmsh.h.
