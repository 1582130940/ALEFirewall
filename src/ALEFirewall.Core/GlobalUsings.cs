// Shared by the executable that compiles the core sources in.
//
// The core targets .NET Framework 4.8 and is compiled directly into the executable,
// so the common namespaces are pulled in once here instead of repeated as using
// directives in every file. Keep this list minimal: anything domain-specific
// (WFP interop, JSON, registry) still gets an explicit using where it is used.

global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
