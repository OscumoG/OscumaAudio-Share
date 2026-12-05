# Conectar Windows y Android

La **alpha.12** ofrece tres rutas. Todas transportan la misma sesión TLS y permiten enviar el micrófono y recibir el audio del PC simultáneamente. **Preparar el enlace no activa audio**. En el primer emparejamiento se inicia el servidor, se introduce o escanea su código y se habilita cada dirección en ambos extremos. El puerto predeterminado es `49821`; debe coincidir en las dos aplicaciones.

Desde alpha.11 se recuerdan el emparejamiento y los canales que elegiste. Al reabrir una sesión que dejaste activa, los canales pueden recuperarse después de autenticar el PC y comprobar los permisos y rutas disponibles. **Pausar** conserva ambos canales apagados; **Desconectar** desactiva la recuperación automática. Los códigos y la intención de reanudar se guardan protegidos, separados de los archivos de ajustes. Consulta [sesiones recordadas y segundo plano](remembered-sessions.md).

Las aplicaciones requieren Windows 10 2004 (build 19041) o posterior y Android 8.0 (API 26) o posterior. Wi-Fi Direct necesita además adaptadores y controladores compatibles.

| Ruta | Selector Windows | Selector Android | Requisito principal |
|---|---|---|---|
| Red local o Internet compartido por USB | **Red local** | **Red local** | Una red que permita comunicar ambos equipos y la IP de Windows en ella |
| Wi-Fi Direct · experimental | **Wi-Fi Direct** | **Wi-Fi Direct** | Adaptadores compatibles, permisos Android y confirmación del teléfono en Windows |
| Túnel por cable con ADB | **USB mediante ADB** | **USB mediante ADB** | Android Platform-Tools en Windows, depuración USB y autorización del PC |

La captura del audio del PC usa WASAPI sobre las salidas habituales y no necesita una salida virtual. La voz puede enviarse a un **cable o mezclador virtual existente**, seleccionando su extremo de reproducción y usando su extremo de grabación en la aplicación de destino. La entrada propia OscumaAudio Microphone permanece como alternativa pendiente de paquete firmado y validado. Consulta [la guía de destinos de voz](microphone.md); el monitor opcional sirve para escuchar la voz, pero por sí solo no crea un micrófono del sistema.

## Escanear el QR del PC

1. En Windows, inicia el servidor y abre **Conexión → Mostrar QR**. Elige la dirección de la red que comparte el teléfono.
2. En Android, abre **Conexión → Escanear QR** y concede el permiso de cámara si lo solicita. Alpha.12 abre un visor vertical con marco cuadrado.
3. Coloca el QR completo, incluido su borde blanco, dentro del marco. Deja unos centímetros de separación para que la cámara pueda enfocar y evita reflejos en la pantalla.
4. Al reconocerlo se vuelve al panel con la dirección, el puerto y el código rellenados. Revisa los datos y pulsa **Conectar al PC**.

Actualiza ambas aplicaciones a alpha.12 para usar el nuevo encuadre del teléfono y la imagen mejorada del PC. El formato QR sigue siendo compatible con versiones anteriores. Si una cámara no consigue enfocar, puedes introducir los mismos datos manualmente; el permiso de micrófono no es necesario para escanear.

## Red local / USB compartido

1. Conecta ambos equipos a la misma red. Para usar un cable sin depuración, conecta el teléfono y activa **Compartir Internet por USB** en los ajustes de Android; su disponibilidad y nombre dependen del fabricante.
2. En Windows elige **Red local**. La lista muestra las IPv4 activas por interfaz; actualízala después de conectar el cable o cambiar de red. Identifica la dirección de la interfaz que comunica con el teléfono.
3. Inicia el servidor. En Android elige **Red local**, introduce esa dirección, el puerto y el código que muestra Windows, o usa **Escanear QR**; pulsa **Conectar al PC**. Si ese destino ya está recordado, puedes dejar el código vacío.
4. En la primera conexión, activa micrófono, audio del PC o ambas direcciones en los dos extremos. En conexiones posteriores pueden recuperarse los canales que dejaste activos. El permiso de micrófono solo es necesario si vas a transmitir la voz.

Este modo escucha en todas las interfaces IPv4 de Windows. Si el cortafuegos pregunta, permite la app para la red que estás usando. Una red de invitados que aísla sus clientes puede impedir la conexión. Compartir Internet por USB se trata como un enlace IP local: no es Wi-Fi Direct y no requiere ADB.

## Wi-Fi Direct

El soporte nativo está implementado en las dos aplicaciones, pero **sigue siendo experimental hasta probarlo con hardware real**. Windows debe poder crear un grupo Wi-Fi Direct con su adaptador y controlador. La función **Zona con cobertura inalámbrica móvil** de Windows puede impedirlo; apágala si interfiere. No se necesita un router para el grupo.

1. En Windows selecciona **Wi-Fi Direct** y pulsa **Preparar Wi-Fi Direct**. Espera a que el estado indique que está disponible. El nombre del PC ayuda a identificarlo.
2. En Android selecciona **Wi-Fi Direct**, mantén el Wi-Fi encendido y concede el permiso solicitado. Pulsa **Buscar PCs**, selecciona el PC en la lista y pulsa **Enlazar PC**.
3. Acepta en Windows la solicitud del teléfono. El enlace usa PBC, la modalidad de confirmación de Wi-Fi Direct; el sistema también puede mostrar su propia confirmación. El PC actúa como propietario del grupo y admite un teléfono a la vez.
4. Espera a que ambas aplicaciones indiquen que el enlace está listo. Windows muestra **IP del PC en el enlace** y Android obtiene automáticamente la IPv4 del propietario del grupo. No escribas una dirección supuesta: puede cambiar entre conexiones.
5. Inicia el servidor en Windows. Introduce o escanea en Android el puerto y el código de emparejamiento; pulsa **Conectar al PC**. En la primera conexión activa las direcciones de audio que quieras usar en ambos extremos. Un PC ya recordado puede recuperar su sesión después de preparar el grupo; guardar el emparejamiento no crea por sí solo un nuevo enlace Wi-Fi Direct.

En Android 13 o posterior se solicita acceso a dispositivos Wi-Fi cercanos. En Android 12 o anterior, el descubrimiento necesita permiso de ubicación precisa y el ajuste de ubicación activado; la aplicación no obtiene ni calcula tu posición. Los botones **Ajustes Wi-Fi** y, cuando corresponde, **Ajustes de ubicación** abren la configuración del sistema. Denegar estos permisos impide preparar Wi-Fi Direct, pero deja disponibles red local y USB mediante ADB.

Windows escucha únicamente en su IPv4 del grupo y conserva la confirmación TLS por código. El emparejamiento Wi-Fi Direct no concede permiso para capturar el micrófono ni compartir el audio del PC. Si Android termina como propietario del grupo, la app indica que debe crearse primero el anfitrión Windows y cancela su intento; no sustituye un grupo ajeno para corregirlo.

### Cerrar o salir de la pantalla

La búsqueda inicial de equipos se pausa al salir de la pantalla. **Al pulsar Enlazar PC se inicia un servicio en primer plano que conserva la negociación y el grupo**, aunque aún no hayas conectado el audio. Puedes cambiar de app para copiar el código o bloquear la pantalla; el micrófono y el audio siguen apagados. La notificación **Wi-Fi Direct · audio apagado** incluye **Desconectar**. En Android 13 o posterior se solicita permiso para mostrar notificaciones; denegarlo no activa audio ni bloquea el enlace. Al iniciar la sesión, el mismo servicio continúa manteniendo la conexión, también al rotar la pantalla.

**Cerrar enlace** en Android desconecta también la sesión de audio. En alpha.11, Home, **Continuar en segundo plano** y quitar la tarea de recientes conservan el servicio y su notificación; utiliza **Desconectar** para detenerlos. Android puede terminar el servicio y la aplicación no lo reinicia automáticamente en segundo plano.

En Windows, primero detén y desconecta la sesión y después cierra el enlace Wi-Fi Direct. Cambiar de modo o salir completamente de la aplicación Windows libera el enlace propio; cerrar la ventana con **Cerrar a la bandeja** activado conserva la aplicación en ejecución. Una pérdida del grupo detiene la sesión. Para recuperar un enlace que ya no existe, vuelve a prepararlo; la aplicación no se une a otro equipo por su cuenta ni cierra grupos ajenos.

## USB mediante ADB

Esta ruta prepara `adb reverse` desde Windows. **No es USB Accessory nativo**: necesita depuración USB y una copia de Android Platform-Tools instalada por ti. `adb.exe` no viene en la descarga de OscumaAudio y la app no lo descarga automáticamente.

1. Conecta un cable de datos, activa **Depuración USB** en las opciones de desarrollador de Android y acepta en el teléfono la autorización del PC.
2. En Windows elige **USB mediante ADB**. Usa **Detectar ADB instalado** para buscarlo en Android SDK o `PATH`, o **Seleccionar adb.exe** para indicar su ubicación dentro de Android Platform-Tools.
3. Pulsa **Buscar teléfonos USB**, selecciona el teléfono autorizado y pulsa **Preparar USB**. Si aparece sin autorización, acepta la solicitud en Android y vuelve a buscar. Un dispositivo desconectado o no autorizado no permite preparar el túnel.
4. En Android elige **USB mediante ADB**. La dirección pasa automáticamente a `127.0.0.1`; utiliza el mismo puerto que preparaste en Windows. Inicia el servidor en Windows, introduce o escanea el código en Android y pulsa **Conectar al PC**. Si ese destino está recordado, puedes dejar el código vacío.
5. En la primera conexión activa las direcciones de audio deseadas en ambos extremos; después se pueden recuperar las que dejaste activas. No hace falta unir los equipos a una misma red Wi-Fi para este túnel por cable.

El servidor Windows escucha solo en `127.0.0.1`. ADB lleva el puerto local del teléfono al mismo puerto local del PC; no se publica el servidor de audio en las interfaces LAN. Antes de iniciar la sesión, Windows vuelve a comprobar el teléfono, su transporte y el destino del mapeo. El emparejamiento recordado no sustituye esa preparación. Si cambias de puerto, retira el enlace anterior y vuelve a prepararlo. Si desconectas y vuelves a conectar el cable, puede cambiar el transporte y ser necesaria una preparación nueva.

### Retirar el túnel y conservar otros mapeos

Detén el audio y pulsa **Retirar túnel USB** antes de quitar el cable. También se intenta retirarlo al cambiar de modo y salir completamente de la aplicación Windows. Cerrar la ventana a la bandeja conserva la sesión y su túnel. Si ya había un mapeo del mismo puerto al mismo destino, la app lo reutiliza y avisa de que lo conservará al salir. Un mapeo hacia otro destino produce un error y no se sobrescribe.

Para retirar un mapeo creado por la app, se vuelven a comprobar el número de serie, el transporte y el destino. No se borran todos los mapeos ni se detiene el servidor ADB. ADB no ofrece una operación atómica de «retirar solo si sigue siendo el mismo»: evita modificar ese puerto desde otra herramienta mientras lo preparas o retiras en OscumaAudio.

Al salir completamente de la aplicación Windows, el audio se detiene primero y se solicita cancelar la retirada si no termina en tres segundos; liberar el proceso ADB puede añadir algo de tiempo al cierre. Si el teléfono desaparece, la operación se cancela o no se puede verificar el resultado, **puede quedar un mapeo pendiente sin servidor de audio activo**. Una preparación cancelada también puede haber alcanzado ADB antes de que llegue la cancelación. La app conserva un resultado incierto en vez de borrar a ciegas; revisa ese puerto con Platform-Tools si necesitas retirarlo manualmente. No hace falta usar `reverse --remove-all`.

## Si no llega a conectar

| Síntoma | Qué revisar |
|---|---|
| Wi-Fi Direct no se crea o no aparece | Wi-Fi encendido, compatibilidad del adaptador, hotspot de Windows, permisos Android y búsqueda iniciada después del anfitrión Windows |
| Hay un grupo Wi-Fi Direct previo | Ciérralo desde la app o los ajustes que lo crearon; OscumaAudio no lo elimina para reemplazarlo |
| El teléfono ADB aparece sin autorización o no disponible | Cable de datos, depuración USB, solicitud de autorización visible y una búsqueda nueva después de autorizar |
| El enlace está listo pero falla el audio | Servidor Windows iniciado, mismo puerto, emparejamiento vigente y ambas autorizaciones de la dirección que intentas usar |
| Se recuerda el PC pero no se conecta | Comprueba la dirección actual y que el servidor o túnel estén listos. Android hace un intento al abrir o volver al panel; también puedes pulsar Conectar con el código vacío para ese mismo destino |
| Cambió el código o se restableció el emparejamiento | Escanea el nuevo QR. La identidad anterior no se sustituye automáticamente ni permite recuperar canales en otro PC |

Estas indicaciones no sustituyen las pruebas físicas pendientes. El estado de compilaciones, pruebas sintéticas y validación del controlador se mantiene en [Pruebas y límites](testing.md).

## Referencias

- [Microsoft: Wi-Fi Direct y convivencia con Mobile Hotspot](https://learn.microsoft.com/en-us/windows-hardware/drivers/partnerapps/wi-fi-direct).
- [Android: conexiones Wi-Fi Direct y permisos](https://developer.android.com/develop/connectivity/wifi/wifi-direct).
- [Android: ADB y autorización de depuración USB](https://developer.android.com/tools/adb).
- [Android: descarga de SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools).
