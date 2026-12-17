# MyForest para Windows 11 🌲

Port a Windows 11 de [MyForest para macOS](https://github.com/mglambert/myforest) (Swift/SwiftUI),
con dos cosas nuevas:

- **Bloqueo de ocio durante cada sesión de foco**, en el PC y en el celular Android.
- **El celular se conecta por la Wi-Fi de la casa**: abre la misma interfaz en el navegador, sin
  instalar nada.

SwiftUI no corre en Windows, así que esto es una reimplementación en C#/.NET 10 que conserva la mecánica (Pomodoro por proyecto, 10 s de gracia, árbol marchito al
rendirse, bosque isométrico, To-Do) y **el formato de `forest_data.json`**: el archivo se puede
copiar entre las dos versiones.

## Cómo está armado

```
.
├── src/MyForest.Core/     lógica sin dependencias de Windows (se prueba en cualquier SO)
│   ├── Models.cs, Json.cs       modelos y JSON compatibles con la versión Swift
│   ├── FocusEngine.cs           temporizador / cronómetro / Pomodoro (traducido de ForestStore.swift)
│   ├── ForestService.cs         datos + temporizador + bloqueo, con su persistencia
│   └── Blocking/                reglas, pases de emergencia, hosts y mensajes DNS
├── src/MyForest.App/      app de Windows: bandeja, ventana WebView2, servidor HTTP y bloqueo
│   └── wwwroot/                 interfaz web (la misma en el PC y en el celular)
├── tests/MyForest.Core.Tests/
├── scripts/               publicar.sh, instalar.ps1, desinstalar.ps1
└── docs/api.md            contrato entre la interfaz y el servidor
```

La app corre en la bandeja del sistema. Un servidor local (`0.0.0.0:8765`) sirve la interfaz al
PC (en una ventana WebView2) y al celular (en su navegador). El temporizador vive en el PC: las dos
pantallas muestran la misma sesión. Las rutas `/api` piden un token, y el celular lo recibe al
escanear el QR.

## Qué se bloquea y cómo

El bloqueo está activo **sólo mientras dura una sesión de foco**. Cada categoría tiene un nivel:

| Nivel | Durante la sesión |
|---|---|
| `bloqueado` | No hay forma de abrirlo. La única salida es rendirse, y el árbol se marchita. |
| `friccion` | Se abre con un **pase de emergencia**: escribes el motivo (mínimo 20 caracteres), esperas 60 s, confirmas "¿todavía lo necesitas?" y tienes 10 min. Máximo 3 pases por sesión. Los motivos quedan en la nota del árbol y en `pases.jsonl`. |
| `permitido` | Nunca se bloquea, aunque otra categoría bloquee un dominio que lo contiene. |

Las reglas por defecto están en `src/MyForest.Core/Blocking/BlockConfig.cs`. Se editan en la
pestaña **Bloqueo** o en `%APPDATA%\MyForest\bloqueo.json`, y **no se pueden cambiar a mitad de
sesión**.

**En el PC:**
- **Sitios:** una sección del archivo `hosts` que se agrega al empezar la sesión y se quita al
  terminar. Funciona en todos los navegadores.
- **Programas:** los de la lista (`steam.exe`, `Discord.exe`…) se cierran apenas se abren.
- **Cerrar la app no sirve para saltarse el bloqueo:** si se sale durante una sesión, el árbol se
  marchita. Si la app estuvo cerrada más de 2 min, la sesión se da por abandonada al volver.

**En el celular**, el PC hace de servidor DNS. Durante la sesión responde `0.0.0.0` a los dominios
bloqueados (y a todos sus subdominios). Eso deja sin conexión también a las apps (Instagram,
TikTok, YouTube), no sólo al navegador. Fuera de sesión, sólo reenvía las consultas a 1.1.1.1.

Límites (es autocontrol, no control parental):
- Con datos móviles, o en otra Wi-Fi, el celular no se bloquea.
- Si el router entrega DNS por IPv6, el celular podría usarlo y saltarse el filtro.
- Las conexiones que ya estaban abiertas al empezar la sesión pueden durar unos minutos.
- En el PC, quien tenga permisos de administrador puede editar `hosts` a mano.

## Instalación en el laptop

1. Copia `MyForest-windows.zip` al laptop y descomprímelo.
2. Abre PowerShell **como administrador** en esa carpeta y ejecuta:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\instalar.ps1
   ```
   El script copia la app a `C:\Program Files\MyForest`, abre los puertos 8765/TCP y 53/UDP sólo
   para la red local, registra una tarea que arranca MyForest al iniciar sesión con privilegios
   (sin pedir UAC cada vez) y crea el acceso directo en el menú Inicio.
3. La red Wi-Fi de la casa tiene que estar como **Privada**: Configuración → Red e Internet →
   Wi-Fi → (tu red) → Tipo de perfil de red → Privada.
4. Recomendado: en el router, reserva una IP fija para el laptop (reserva DHCP), para que no
   cambie la dirección que usa el celular.

Para desinstalar: `.\desinstalar.ps1`. Agrega `-BorrarDatos` para borrar también el bosque.

## Conectar el celular (Xiaomi con HyperOS)

1. Con el celular en la misma Wi-Fi, abre MyForest en el PC → **Bloqueo** → **Conectar celular**
   y escanea el QR. Se abre la app en el navegador; puedes agregarla a la pantalla de inicio
   desde el menú de Chrome.
2. Para que el bloqueo alcance al celular:
   - Ajustes → Wi-Fi → toca la red de la casa → **Configuración de IP: Estática**.
   - Completa IP, puerta de enlace y longitud de prefijo con los valores que ya tenía la red.
   - **DNS 1:** la IP del PC (la muestra la pestaña Bloqueo).
   - **DNS 2:** la IP del router. Si el PC está apagado, el celular navega normal.
3. Ajustes → Conexión y compartir → **DNS privado → Desactivado**. Con DNS privado activo, Android
   ignora el DNS de la Wi-Fi.
4. Prueba: empieza una sesión de 5 min en el PC y abre Instagram en el celular. No debería cargar.

## Compilar

Hace falta el SDK de .NET 10. Se puede compilar desde Linux:

```bash
dotnet test tests/MyForest.Core.Tests   # lógica, en cualquier SO
./scripts/publicar.sh                   # genera publish/MyForest-windows.zip
```

Durante el desarrollo, en Windows: `dotnet run --project src/MyForest.App -- --sin-elevar`. Así
corre sin elevar, y el bloqueo de sitios del PC y el DNS quedan desactivados con su aviso en la
pestaña Bloqueo.

## Datos

Todo queda en `%APPDATA%\MyForest\`:

| Archivo | Qué guarda |
|---|---|
| `forest_data.json` | Proyectos, sesiones, To-Do y ajustes, en el mismo formato que la versión macOS. |
| `bloqueo.json` | Reglas de bloqueo. |
| `config.json` | Token del celular y puertos. Si borras el token, se genera otro y hay que volver a escanear el QR. |
| `pases.jsonl` | Registro de los pases de emergencia pedidos. |
| `sesion_activa*.json` | La sesión en curso, para retomarla si la app se reinicia. |
| `registro.log` | Errores y procesos cerrados. |
