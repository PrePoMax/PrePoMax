# lib\CaeGlobals.dll - octree license notice

## NetOctree

The `Octree` namespace of `CaeGlobals.dll` is compiled from the source in `CaeGlobals/Octree` of the PrePoMax
repository. Its octree classes (`BoundsOctree`, `PointOctree` and their nodes) and the `BoundingBox`, `MathExtensions`,
`Point` and `Ray` types are taken from NetOctree, a dynamic, loose octree in C# published at
https://github.com/mcserep/NetOctree, as it was from the commit 125cf67a5850dd2f0e61eb2a83e893577f338b17
(14 April 2019) up to the tag `v1.0.2`, all of which carry the same source of these files. NetOctree is Máté Cserép's port of UnityOctree by Nition,
https://github.com/Nition/UnityOctree, to plain C# without the Unity engine.

Copyright (c) 2014, Nition, http://www.momentstudio.co.nz/
Copyright (c) 2017, Máté Cserép, http://codenet.hu

It is licensed under the **BSD 2-Clause License**. `LICENSE` beside this notice is `LICENSE` of NetOctree at that
commit, unchanged since and naming both copyright holders; the file headers call it `LICENCE`.

## Changes in PrePoMax

PrePoMax has modified these files: they compute in `double` instead of `float`, report through exceptions and debug output
instead of NLog, and add queries by a plane. `IIntersect`, `Plane` and `PointCloud` in `CaeGlobals/Octree/Data` are
PrePoMax's own code under PrePoMax's GPL-3.0 and carry its file header.
