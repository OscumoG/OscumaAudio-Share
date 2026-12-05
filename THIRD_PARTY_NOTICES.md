# Componentes de terceros

El código original del proyecto se distribuye bajo [MIT](LICENSE). Los avisos siguientes y las licencias de los archivos adaptados prevalecen para sus respectivos componentes; añadir MIT al proyecto no cambia sus términos originales.

## Concentus: Opus administrado

La alpha.9 utiliza [Concentus](https://github.com/lostromb/concentus) para codificar
y decodificar Opus. Windows referencia el paquete NuGet **Concentus 2.2.2**.
Android compila las fuentes Java fijadas al commit
`9edc8dcd3ae9f3fa4793c03ff3caeaec1add42c5`, conservadas sin modificar en
`third_party/concentus/java/`. Su licencia BSD se distribuye íntegra en
`docs/licenses/Concentus-LICENSE.txt` y `assets/licenses/` del APK. El manifiesto
de procedencia contiene los hashes SHA-256 de los 124 archivos y la licencia.

## Panel Windows: Microsoft WebView2 SDK

El panel local de Windows referencia **Microsoft.Web.WebView2 1.0.3537.50**.
Se conservan los términos y avisos oficiales del paquete en
`docs/licenses/WebView2-LICENSE.txt` y `WebView2-NOTICE.txt`, incluidos en el
instalador. No se redistribuye el WebView2 Runtime dentro del paquete; el panel
usa una instalación disponible y conserva la interfaz nativa básica como
alternativa si falta. [Documentación oficial](https://learn.microsoft.com/microsoft-edge/webview2/).

## Generación QR: qrcode-generator

El JavaScript de [kazuhikoarase/qrcode-generator](https://github.com/kazuhikoarase/qrcode-generator)
se distribuye sin modificar en `ui/vendor/qrcode.js`, fijado al commit
`83b7e8fe3fddd3b0368dbafd6ce56995bd25e3c8`. Copyright (c) 2009 Kazuhiko Arase.
La licencia MIT íntegra está en `docs/licenses/QRCode-LICENSE.txt`, incluida
en ambas aplicaciones. `third_party/qrcode-generator/upstream.lock.json`
registra los hashes de la fuente y licencia.

## Escáner QR Android: ZXing y ZXing Android Embedded

El escáner nativo utiliza [ZXing Android Embedded 4.3.0](https://github.com/journeyapps/zxing-android-embedded)
y [ZXing Core](https://github.com/zxing/zxing). Se conservan las licencias
Apache-2.0 y los avisos requeridos en `docs/licenses/ZXing-Android-Apache-2.0.txt`,
`ZXing-Core-LICENSE.txt` y `ZXing-NOTICE.txt`, también empaquetados como assets
del APK y accesibles desde Créditos y licencias. La cámara se abre mediante
una acción explícita; los recursos del escáner se incluyen en la aplicación.

## Audio Share 0.3.4

OscumaAudio Share incorpora código portado y adaptado de [Audio Share](https://github.com/mkckr0/audio-share), fijado al tag `v0.3.4` y al commit `342751fe675367483170b002ec6054e243966dc0`.

Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>

La captura WASAPI y el reconocimiento de formatos de `server-core/src/win32/audio_manager_impl.cpp` se adaptan a C# en `AudioShareLoopbackCapture`, `AudioSharePcmConverter` y `AudioShareCapturePump`. La reproducción con `AudioTrack`, su liberación y el efecto de realce de `AudioPlayer.kt` se adaptan a Java en `AudioSharePlayback` y `AudioShareLoudness`; las opciones y controles de reproducción también toman sus rangos de `AudioScreen.kt` y sus valores de referencia de `values.xml`.

Estas partes se distribuyen bajo **Apache License 2.0**. La licencia completa está en `docs/licenses/AudioShare-Apache-2.0.txt`; la atribución de esta distribución, en `docs/licenses/AudioShare-NOTICE.txt`. La revisión original no contiene un `NOTICE` separado. Los archivos derivados conservan los avisos originales e identifican sus modificaciones. Los hashes de origen y el mapa de archivos quedan en `third_party/audio-share/upstream.lock.json`.

El paquete Windows incluye estos textos; el APK los incluye en `assets/licenses/`. La integración mantiene el protocolo y el emparejamiento de OscumaAudio Share. Los componentes de red, recursos y dependencias propios de la aplicación original no se incorporan. Detalles: `docs/audio-share-integration.md`.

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


## Cockos WDL: remuestreo incluido en NAudio.Core

La conversión de frecuencia utiliza `NAudio.Dsp.WdlResampler`, distribuido dentro de NAudio.Core 2.2.1. Su cabecera identifica el motor original de Cockos WDL, el port a C# de Mark Heath y su uso en NAudio con permiso de Justin Frankel.

Copyright (C) 2005 and later Cockos Incorporated

Se conserva íntegra la cabecera de licencia y atribución de ese archivo en `docs/licenses/NAudio-WDL-LICENSE.txt`, incluida en la distribución Windows. La clase se utiliza desde la biblioteca existente; no se incorpora una copia modificada de su fuente al proyecto.

Fuente de referencia: https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Core/Dsp/WdlResampler.cs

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
