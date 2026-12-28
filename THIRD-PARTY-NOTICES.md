# Third-party notices

3DFastCraft depends on the packages below. Each is covered by its own licence, which governs
that component regardless of the terms in [LICENSE](LICENSE).

Except for three.js, none of these are redistributed in source form here; they are restored from NuGet at build time
and bundled into the standalone executable produced by `build.bat`.

| Package | Licence | Project |
|---|---|---|
| HelixToolkit | MIT | https://github.com/helix-toolkit/helix-toolkit |
| HelixToolkit.SharpDX.Core | MIT | https://github.com/helix-toolkit/helix-toolkit |
| HelixToolkit.SharpDX.Core.Wpf | MIT | https://github.com/helix-toolkit/helix-toolkit |
| SharpDX and its SharpDX.* packages | MIT | https://github.com/sharpdx/SharpDX |
| Cyotek.Drawing.BitmapFont | MIT | https://github.com/cyotek/Cyotek.Drawing.BitmapFont |
| Microsoft.Extensions.Logging.Abstractions | MIT | https://github.com/dotnet/runtime |
| ManifoldRust (a Rust port of the Manifold geometry library, with its native `manifold_rs.dll`) | Apache-2.0 | https://github.com/larsbrubaker/manifold-rust |
| Microsoft Visual C++ Runtime (`vcruntime140.dll`, needed by `manifold_rs.dll`) | Microsoft Visual C++ Redistributable licence | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |
| Clipper2 (polygon offsetting and clipping, by Angus Johnson) | Boost Software License 1.0 | https://github.com/AngusJohnson/Clipper2 |
| .NET runtime and `System.*` libraries | MIT | https://github.com/dotnet/runtime |
| ASP.NET Core (the server behind `--web`) | MIT | https://github.com/dotnet/aspnetcore |
| three.js 0.187 (the web interface's 3D view; its source is in `src/FastCraft3D/Web/site/vendor`, with its licence) | MIT | https://github.com/mrdoob/three.js |

The test project additionally uses:

| Package | Licence | Project |
|---|---|---|
| xUnit.net | Apache-2.0 | https://github.com/xunit/xunit |
| Microsoft.NET.Test.Sdk | MIT | https://github.com/microsoft/vstest |

## Code that follows another project

The boolean fallback in `src/FastCraft3D.Geometry/Csg` - the BSP tree, plane and polygon classes -
is written to follow the algorithm and structure of **csg.js** by Evan Wallace
(https://github.com/evanw/csg.js), which is licensed as below. Nothing is restored from a package
for it; it is part of this source, so its notice goes with it.

> Copyright (c) 2011 Evan Wallace (http://madebyevan.com/)
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

LAZ point clouds are read by `src/FastCraft3D/Io/LazPoints.cs`, written in C# to follow
**[LASzip](https://github.com/LASzip/LASzip)** by Martin Isenburg, rapidlasso GmbH, and
**[laz-perf](https://github.com/hobuinc/laz-perf)** by Hobu, Inc., (c) 2007-2014 Martin Isenburg and
(c) 2014 Uday Verma. Both are under the [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0).
It is changed from them: it only reads, and only a point's place and class. The arithmetic decoder in
it follows theirs, which is Amir Said's:

> Copyright (c) 2019 by Amir Said (said@ieee.org) & William A. Pearlman (pearlw@ecse.rpi.edu)
>
> Redistribution and use in source and binary forms, with or without modification, are permitted
> provided that the following conditions are met:
>
> 1. Redistributions of source code must retain the above copyright notice, this list of conditions
> and the following disclaimer.
>
> 2. Redistributions in binary form must reproduce the above copyright notice, this list of
> conditions and the following disclaimer in the documentation and/or other materials provided with
> the distribution.
>
> THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR
> IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND
> FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR
> CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
> DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
> DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER
> IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF
> THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Open CASCADE Technology

STEP files are read by `StepConverter.exe`, a program of its own in the `Step` folder beside the app,
which uses the libraries of [Open CASCADE Technology](https://github.com/Open-Cascade-SAS/OCCT) 7.9.3,
Copyright (c) OPEN CASCADE SAS, under the GNU Lesser General Public License 2.1 with the Open CASCADE
exception. Both texts are in that folder. The libraries are unchanged, and are files of their own so
that they can be replaced: `tools/step/build.ps1` fetches their source and builds them.

## A note on SharpDX

SharpDX has been unmaintained since 2019 and its repository is archived. It is used here through
HelixToolkit, which still depends on it. It works on Windows 11 and is fully managed — it calls
the system Direct3D libraries by P/Invoke rather than shipping native binaries — but it is the
project's main long-term dependency risk. The modelling core deliberately contains no renderer
types, so the viewport can be replaced without touching the geometry, model or file-format code.
