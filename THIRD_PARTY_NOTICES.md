# Componentes de terceros

## Controlador de micrófono: SysVAD / Windows Driver Samples

El proyecto `drivers/windows` deriva de SysVAD de Microsoft Windows Driver Samples. La revisión upstream, sus archivos y sus hashes quedan fijados en `drivers/windows/upstream.lock.json`. El script de preparación conserva los avisos de Microsoft y aplica las modificaciones de OscumaAudio Share.

Esta parte se distribuye bajo **Microsoft Public License (MS-PL)**. La licencia completa se conserva en `drivers/windows/LICENSE-MS-PL.txt`. No debe describirse como código MIT ni retirarse sus avisos al redistribuir las fuentes o el controlador derivado. La aplicación y el APK no incluyen un controlador de WO Mic ni de AudioShare.

Proyecto original: https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad

## NAudio 2.2.1

La aplicación Windows utiliza NAudio y sus componentes, distribuidos bajo la licencia MIT.
Proyecto: https://github.com/naudio/NAudio

Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.


## .NET

El paquete Windows autocontenido también incluye el runtime de .NET y sus avisos de licencia, copiados al paquete como DOTNET-LICENSE.txt y DOTNET-ThirdPartyNotices.txt.

## Windows Runtime: Microsoft.Windows.SDK.NET.Ref

La aplicación usa el targeting pack `Microsoft.Windows.SDK.NET.Ref` para llamar las API Wi-Fi Direct de Windows desde .NET 8. La compilación de la alpha.5 resuelve la versión `10.0.19041.56` y conserva sin modificar `Microsoft.Windows.SDK.NET.dll` y `WinRT.Runtime.dll` junto a la aplicación.

© Microsoft Corporation. All rights reserved.

Este paquete se rige por los [términos del SDK de Windows](https://aka.ms/WinSDKLicenseURL), indicados en su metadata NuGet. La [lista oficial de redistribución, sección Microsoft.Windows.SDK.NET.Ref](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref), incluye estas bibliotecas para permitir llamadas WinRT desde una aplicación. No se distribuyen las herramientas de desarrollo ni el SDK completo.

El código de [C#/WinRT](https://github.com/microsoft/CsWinRT), del que procede `WinRT.Runtime`, está disponible con [licencia MIT](https://github.com/microsoft/CsWinRT/blob/master/LICENSE), Copyright (c) Microsoft Corporation. Se conserva también su texto en `docs/licenses/CsWinRT-LICENSE.txt`.

## Android Platform-Tools / ADB

El asistente USB llama una instalación de `adb.exe` seleccionada o localizada en el equipo del usuario. No se incluye ni se descarga ADB en los paquetes de OscumaAudio Share. Android Platform-Tools se obtiene de [Android Developers](https://developer.android.com/tools/releases/platform-tools) bajo sus propios términos.

## Instalador Windows: NSIS

El instalador `.exe` se construye con NSIS 3.11 y utiliza compresión zlib. El runtime del instalador, sus componentes estándar y este compresor se distribuyen bajo la licencia zlib/libpng. Se conserva el aviso de NSIS en `docs/licenses/NSIS-LICENSE.txt`. No se utiliza el módulo de compresión LZMA en este instalador.

Copyright (C) 1999-2025 Nullsoft and Contributors.

Proyecto y términos: https://nsis.sourceforge.io/ y https://nsis.sourceforge.io/License
