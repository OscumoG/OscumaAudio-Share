# Emparejamiento, canales recordados y segundo plano — alpha.11

OscumaAudio Share recuerda el emparejamiento y los canales que elegiste para que
cerrar y volver a abrir las aplicaciones no obligue a introducir otro código ni
configurar otra vez los interruptores. Cada dispositivo conserva su elección:
para transmitir una dirección, siguen siendo necesarias las autorizaciones de
Windows y Android.

La primera conexión requiere el código o QR del PC. En Android, el PC se guarda
solo después de que la sesión haya verificado la huella del certificado y el
secreto de emparejamiento. Escanear un QR, escribir un código, intentar una
conexión fallida, importar ajustes o elegir un perfil no convierte un destino en
un PC recordado.

## Qué sucede con cada acción

| Acción | Sesión actual | Próxima apertura |
| --- | --- | --- |
| Activar o apagar un canal | Cambia esa autorización local | Conserva la última elección que aceptó la aplicación |
| Pausar todo | Mantiene la conexión, con los dos canales apagados | Puede recuperar la conexión, con audio apagado |
| Desconectar / Detener y desconectar | Detiene la sesión y guarda los canales apagados | No inicia automáticamente esa sesión; conserva el emparejamiento para conectar manualmente |
| Cerrar la ventana Windows con **Cerrar a la bandeja** activado | La aplicación y el audio siguen funcionando | El icono de la bandeja vuelve a mostrar la misma sesión |
| Salir completamente de Windows, incluida **Salir y desconectar** en la bandeja | Libera audio, servidor y enlaces propios | Conserva la intención anterior: al abrir de nuevo puede recuperar la sesión y los canales |
| Android: Home, **Continuar en segundo plano** o quitar la tarea de recientes | El servicio en primer plano conserva la sesión y su notificación | Abrir el panel vuelve a mostrar esa sesión si sigue viva |
| Android o el sistema terminan el proceso | Los recursos de ese proceso dejan de funcionar | La app no se reinicia sola; al abrirla en pantalla puede recuperar la sesión guardada |
| **Olvidar PC** en Android | Desconecta y elimina el emparejamiento local | Es necesario introducir o escanear de nuevo el código |
| **Restablecer emparejamiento** en Windows | Detiene la sesión y cambia la identidad y el secreto del servidor | Los códigos anteriores dejan de autenticar; hay que escanear el nuevo |

Si quieres mantener el emparejamiento pero evitar que una apertura posterior
recupere audio, usa **Pausar todo** o **Desconectar** antes de salir. Bajar el
volumen a 0 % no equivale a apagar un canal ni cerrar el micrófono.

## Android: volver al PC recordado

Al abrir o volver al panel visible, Android hace un intento de conexión si la
sesión guardada estaba activa. Utiliza la dirección, puerto, modo y credenciales
del registro protegido. Si el PC aún no está disponible, puedes volver al panel
después de prepararlo o pulsar **Conectar al PC**. No hay un ciclo de reintentos
que abra el micrófono desde segundo plano.

Para reconectar manualmente con el destino recordado, deja vacío el campo de
código. El código nativo solo reutiliza la credencial si coinciden dirección,
puerto y modo. Otro destino necesita su código. La verificación TLS permanece
activa: tener la misma dirección IP no basta para sustituir la identidad del PC.

Los interruptores anteriores se aplican después de autenticar el PC y mientras
el panel está visible. Si la aplicación pasa al segundo plano durante la
autenticación, la conexión puede terminar de prepararse, pero la restauración de
canales espera a que vuelvas al panel. Un micrófono cuyo permiso fue revocado no
se activa ni solicita permiso automáticamente; la recepción del audio del PC
puede recuperarse de forma independiente.

Una pausa explícita también se respeta si llega desde una notificación mientras
la conexión todavía está autenticando. La respuesta tardía del servidor no
puede deshacer esa pausa.

### Mantener audio sin dejar una ventana abierta

Con una sesión iniciada, pulsa **Continuar en segundo plano**, usa Home o quita
la tarea de recientes. La ventana puede desaparecer mientras el servicio sigue
funcionando. La notificación incluye **Pausar audio** y **Desconectar**; ambas
acciones actualizan también la elección guardada.

Android puede detener un servicio por una acción del usuario, restricciones del
sistema o del fabricante. OscumaAudio utiliza `START_NOT_STICKY`: no intenta
resucitar el servicio, arrancar al reiniciar el teléfono ni recuperar el
micrófono sin volver a abrir la aplicación. La ubicación exacta de la
notificación y de la lista de aplicaciones activas depende de Android. En
Android 13 o posterior, concede el permiso de notificaciones para poder usar
sus controles desde el área de notificaciones.

## Windows: identidad estable y bandeja

Windows conserva el certificado, su clave privada y el secreto del servidor.
Así, cerrar y reabrir el servidor no cambia por sí solo el código que Android
ya autenticó. Si el servidor estaba activo al salir, Windows intenta volver a
escuchar cuando la ruta seleccionada esté preparada. Tras una desconexión del
teléfono puede volver a escuchar con la misma identidad; **Detener y
desconectar** cancela esa recuperación.

Los trabajadores de audio empiezan después de autenticar la sesión, y cada
dirección requiere además el interruptor del teléfono. Si un dispositivo
guardado ha desaparecido, se recuperan únicamente las direcciones cuya ruta
actual sea válida. El micrófono configurado con **Mantener para hablar** espera
de nuevo a que pulses su atajo; una tecla que estaba presionada no se restaura.

**Cerrar a la bandeja** controla la X de la ventana y está activado inicialmente.
**Minimizar a la bandeja** es un ajuste independiente. El menú del icono permite
abrir el panel, pausar ambos canales o salir completamente. **Abrir con Windows**
continúa siendo una preferencia local opcional: importar un perfil no la activa.

La identidad persistente del servidor no es una lista de números de serie de
teléfonos. El servidor autentica la posesión del secreto compartido. Comparte el
código solo con tus dispositivos y usa **Restablecer emparejamiento** cuando
quieras invalidar los códigos anteriores.

## Protección y separación de datos

| Plataforma | Datos de emparejamiento | Protección local |
| --- | --- | --- |
| Windows | Certificado con clave privada, secreto, canales elegidos e intención de reanudar | `session.dat` protegido con DPAPI para el usuario actual de Windows; escritura mediante reemplazo atómico |
| Android | Dirección, puerto, modo, secreto, huella TLS, canales elegidos e intención de reanudar | Preferencias privadas cifradas con AES-GCM y una clave no exportable de Android Keystore; IV nuevo en cada guardado |

Los registros se validan antes de usarlos. Un archivo alterado, una clave
inaccesible o un fallo al guardar no producen una copia sin cifrar. La aplicación
comunica el problema y no recupera credenciales que no haya podido validar. El
registro Android se limita a un PC; una conexión autenticada con otro PC lo
sustituye y empieza con sus canales apagados.

La exportación JSON de preferencias no contiene códigos, certificados, claves,
canales autorizados ni la intención de reconectar. Importar una configuración o
aplicar un perfil tampoco modifica las autorizaciones activas. Las grabaciones
WAV y el monitor opcional siguen teniendo sus propios controles: recordar los
canales de transmisión no inicia una nueva grabación ni activa el monitor.

Android Keystore protege la clave de cifrado sin exponer sus bytes a la
aplicación; el respaldo por hardware depende de las capacidades del dispositivo.
En Windows, el archivo DPAPI pertenece a la cuenta que lo creó. Copiar estos
archivos a otra instalación o a otra cuenta no es un mecanismo para transferir
el emparejamiento.

## Límites y actualizaciones

- **Red local:** la dirección guardada debe seguir siendo alcanzable. Si cambia
  la dirección del PC, actualízala y empareja ese destino con su código. No hay
  descubrimiento automático de LAN en esta versión.
- **USB mediante ADB:** recordar el PC no instala Platform-Tools, autoriza
  depuración USB ni crea por sí solo el túnel. Windows sigue comprobando el
  teléfono, transporte, puerto y mapeo antes de escuchar.
- **Wi-Fi Direct:** el grupo debe estar preparado. El registro de audio no
  negocia automáticamente un grupo nuevo ni sustituye uno ajeno.
- **Pérdida de conexión:** el motor detiene la sesión. Android puede recuperarla
  al volver al panel visible; no inicia micrófono desde un servicio relanzado.
- **Actualizaciones Android:** el APK sigue siendo de pruebas. Para instalar
  una actualización sobre la existente se necesita el mismo certificado de
  firma. Desinstalar la app o borrar sus datos elimina el emparejamiento y su
  clave local; será necesario emparejar de nuevo.
- **Instalación y firma Windows:** persistir la sesión no firma el instalador ni
  convierte el controlador de micrófono propio en un controlador validado para
  distribución. Esas limitaciones siguen vigentes.

La validación automatizada incluye cifrado AES-GCM, rechazo de alteraciones,
permisos, restauración tras autenticación, pausa durante conexión, desconexión,
eliminación de emparejamiento, notificación y continuidad al quitar recientes.
Robolectric utiliza una clave JVM para probar el formato cifrado; no reemplaza
las pruebas de Android Keystore, batería, red y audio con un teléfono real. En
[Pruebas y límites](testing.md) se distingue la cobertura automatizada de las
pruebas físicas pendientes.

## Implementación y referencias

- [Registro y ciclo de sesión Windows](../windows/RememberedSession.cs),
  [almacenamiento DPAPI](../windows/WindowsSessionStore.cs) e
  [identidad del servidor](../windows/ServerIdentity.cs).
- [Servicio Android](../android/app/src/main/java/com/oscuma/audioshare/AudioService.java),
  [almacenamiento protegido](../android/app/src/main/java/com/oscuma/audioshare/AndroidPeerStore.java) y
  [registro del PC](../android/app/src/main/java/com/oscuma/audioshare/RememberedPeer.java).
- [Android: sistema Keystore](https://developer.android.com/privacy-and-security/keystore).
- [Microsoft: CryptProtectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata).
- [Guía de conexiones](connections.md) y [ajustes de la aplicación](settings.md).
