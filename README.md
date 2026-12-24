# MyForest para Windows 11 🌲

Port a Windows 11 de [MyForest para macOS](https://github.com/mglambert/myforest) (Swift/SwiftUI),
con dos cosas nuevas:

- **Bloqueo de ocio durante cada sesión de foco**, en el PC y en el celular Android.
- **El celular ve y controla la misma sesión**: abre la interfaz en el navegador, desde cualquier
  red con [Tailscale](#celular-en-cualquier-red-con-tailscale-recomendado) o sólo en la Wi-Fi de
  la casa sin instalar nada.

SwiftUI no corre en Windows, así que esto es una reimplementación en C#/.NET 10 que conserva la
mecánica (Pomodoro por proyecto, 10 s de gracia, árbol marchito al rendirse, bosque isométrico, To-Do) y **el formato de `forest_data.json`**: el archivo se puede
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
├── scripts/               publicar.sh, instalar.ps1, configurar.ps1, desinstalar.ps1
├── installer/             MyForest.iss: instalador .exe (Inno Setup)
├── assets/                ícono
├── .github/workflows/     tests en cada push; instalador y Release en cada etiqueta v*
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

De fábrica se bloquean Instagram, Facebook, Asura Scans, Netflix, Disney+, Prime Video, HBO Max,
Crunchyroll y Movistar TV; YouTube va con fricción; WhatsApp y Telegram, permitidos. «Juegos» y
«Sitios random» vienen vacías para llenarlas. Se bloquea el sitio entero, no partes: con Instagram
bloqueado tampoco hay historias.

Las reglas por defecto están en `src/MyForest.Core/Blocking/BlockConfig.cs`. Se editan en la
pestaña **Bloqueo** o en `%APPDATA%\MyForest\bloqueo.json`, y **no se pueden cambiar a mitad de
sesión**. Si ya guardaste reglas propias, una versión nueva no las cambia; para volver a las de
fábrica, cierra MyForest, borra `bloqueo.json` y ábrelo de nuevo.

**En el PC:**
- **Sitios:** una sección del archivo `hosts` que se agrega al empezar la sesión y se quita al
  terminar. Funciona en todos los navegadores.
- **Programas:** los que agregues a una categoría (`steam.exe`…) se cierran apenas se abren.
- **Cerrar la app no sirve para saltarse el bloqueo:** si se sale durante una sesión, el árbol se
  marchita. Si la app estuvo cerrada más de 2 min, la sesión se da por abandonada al volver.

**En el celular**, el PC hace de servidor DNS. Durante la sesión responde `0.0.0.0` a los dominios
bloqueados (y a todos sus subdominios). Eso deja sin conexión también a las apps (Instagram,
Netflix, YouTube), no sólo al navegador. Fuera de sesión, sólo reenvía las consultas a 1.1.1.1.
El celular llega a ese DNS por Tailscale (en cualquier red) o por la Wi-Fi de la casa.

Límites (es autocontrol, no control parental):
- El bloqueo del celular necesita el PC encendido con MyForest abierto.
- Con Tailscale, apagarlo en el celular salta el bloqueo. Sin Tailscale, el celular sólo se
  bloquea en la Wi-Fi de la casa: con datos móviles u otra Wi-Fi, no.
- Sólo con la Wi-Fi: si el router entrega DNS por IPv6, el celular podría usarlo y saltarse el filtro.
- Las conexiones que ya estaban abiertas al empezar la sesión pueden durar unos minutos.
- En el PC, quien tenga permisos de administrador puede editar `hosts` a mano.

## Instalación en el laptop

**Con el instalador (recomendado):**
1. En la página de [Releases](https://github.com/CIENFUEG0Z/myforest/releases) del repo, descarga
   `MyForest-Setup-<versión>.exe` de la última versión.
2. Ábrelo con doble clic. Como el instalador no está firmado, Windows muestra «Windows protegió tu
   PC»: toca **Más información → Ejecutar de todas formas**. Luego acepta el permiso de
   administrador.
3. Sigue el asistente. Al terminar, MyForest queda en la bandeja del sistema (junto al reloj) y
   arranca solo al iniciar sesión.

El instalador copia la app a `C:\Program Files\MyForest`, crea el acceso directo en el menú Inicio
y corre `configurar.ps1`. Ese script abre los puertos 8765/TCP y 53/UDP sólo para la red local
(y para Tailscale, si ya está instalado) y registra una tarea que arranca MyForest con privilegios
al iniciar sesión, sin pedir UAC cada vez. Para actualizar, instala la versión nueva encima: los
datos se conservan. Para desinstalar: **Configuración → Aplicaciones → MyForest → Desinstalar**.
Esto también quita el firewall, la tarea y el bloqueo en `hosts`; tu bosque queda en
`%APPDATA%\MyForest`.

**Sin instalador (zip):** descomprime `MyForest-windows-<versión>.zip` (también está en Releases).
Abre PowerShell **como administrador** en esa carpeta y ejecuta
`powershell -ExecutionPolicy Bypass -File .\instalar.ps1`. Para desinstalar,
`.\desinstalar.ps1`; agrega `-BorrarDatos` para borrar también el bosque.

**En ambos casos:**
- La red Wi-Fi de la casa tiene que estar como **Privada**: Configuración → Red e Internet →
  Wi-Fi → (tu red) → Tipo de perfil de red → Privada.
- Recomendado: en el router, reserva una IP fija para el laptop (reserva DHCP), para que no
  cambie la dirección que usa el celular.
- Si instalas Tailscale después de MyForest, vuelve a correr la configuración como administrador:
  `powershell -ExecutionPolicy Bypass -File "C:\Program Files\MyForest\configurar.ps1"`.

## Celular en cualquier red con Tailscale (recomendado)

[Tailscale](https://tailscale.com) arma una red privada entre tus dispositivos. Es gratis para uso
personal. Con él, el celular abre MyForest y usa el filtro DNS del PC desde cualquier red, también
con datos móviles. Se configura una sola vez:

> **Usa una cuenta de Tailscale personal, sólo con tu laptop y tu celular.** El ajuste de DNS del
> paso 3 vale para toda la red de Tailscale: en una red compartida (por ejemplo la de un
> laboratorio) mandaría el DNS de todos los equipos a través de tu laptop, y los dejaría sin
> internet cuando lo apagues. El cliente de Tailscale permite tener varias cuentas y cambiar
> entre ellas.

**1. En el laptop**
1. Descarga Tailscale desde [tailscale.com/download/windows](https://tailscale.com/download/windows),
   instálalo e inicia sesión (con Google, Microsoft o GitHub).
2. Vuelve a correr la configuración como administrador:
   `powershell -ExecutionPolicy Bypass -File "C:\Program Files\MyForest\configurar.ps1"`.
   Detecta Tailscale y abre el firewall para él; debe decir «Tailscale detectado».
3. En el ícono de Tailscale (bandeja) → **desmarca «Use Tailscale DNS settings»**. Desde una
   terminal: `tailscale set --accept-dns=false`. El PC no debe usarse a sí mismo como DNS: si
   MyForest se cerrara, el PC se quedaría sin internet. Para el PC ya está el bloqueo por `hosts`.
4. Anota la IP de Tailscale del PC (`100.x.y.z`). La muestran el menú de Tailscale y MyForest →
   **Bloqueo** → **📱 Celular**.

**2. En el celular (Xiaomi con HyperOS)**
1. Instala **Tailscale** desde Play Store e inicia sesión con la misma cuenta.
2. En Ajustes busca «VPN» → toca el engranaje de Tailscale → activa **VPN siempre activa**. Así se
   reconecta sola después de reiniciar el celular.
3. Ajustes → Apps → Tailscale → **Inicio automático** activado y **Ahorro de batería: Sin
   restricciones**. HyperOS cierra las apps en segundo plano si no se hace esto.
4. Ajustes → Conexión y compartir → **DNS privado → Desactivado**.
5. Con Tailscale encendido, abre MyForest en el PC → **Bloqueo** → **📱 Celular** y escanea
   el QR de la opción **A**. Agrega la página a la pantalla de inicio desde el menú de Chrome.

**3. En el panel de Tailscale** ([login.tailscale.com/admin/dns](https://login.tailscale.com/admin/dns))
1. **Global nameservers → Add nameserver → Custom** → la IP de Tailscale del PC (`100.x.y.z`).
2. Activa **Override local DNS**.
3. No agregues un segundo nameserver: con dos, parte de las consultas podría resolverse sin pasar
   por el filtro.

Cuidados:
- Desde ese momento, todos los dispositivos de tu red Tailscale (los que aceptan su DNS) resuelven
  nombres a través del PC. **Si el PC está apagado, esos dispositivos no navegan mientras Tailscale
  esté encendido.** Pausa Tailscale en el celular cuando el PC esté apagado, o quita el nameserver
  en el panel.
- Recomendado: en el panel → Machines → el PC → **Disable key expiry**, para que no se desconecte
  a los 180 días.

Prueba: con el celular en datos móviles, empieza una sesión de 5 min en el PC y abre Instagram en el
celular. No debería cargar. En **Bloqueo**, el número de intentos bloqueados debe subir.

## Celular sólo en la Wi-Fi de la casa (sin instalar nada)

1. Con el celular en la misma Wi-Fi, abre MyForest en el PC → **Bloqueo** → **📱 Celular**
   y escanea el QR de la opción **B**. Se abre la app en el navegador; puedes agregarla a la pantalla de inicio
   desde el menú de Chrome.
2. Para que el bloqueo alcance al celular:
   - Ajustes → Wi-Fi → toca la red de la casa → **Configuración de IP: Estática**.
   - Completa IP, puerta de enlace y longitud de prefijo con los valores que ya tenía la red.
   - **DNS 1:** la IP del PC (la muestra **Bloqueo → 📱 Celular**).
   - **DNS 2:** la IP del router. Si el PC está apagado, el celular navega normal.
3. Ajustes → Conexión y compartir → **DNS privado → Desactivado**. Con DNS privado activo, Android
   ignora el DNS de la Wi-Fi.
4. Prueba: empieza una sesión de 5 min en el PC y abre Instagram en el celular. No debería cargar.

## Compilar y publicar versiones

Hace falta el SDK de .NET 10. Se puede compilar desde Linux:

```bash
dotnet test tests/MyForest.Core.Tests   # lógica, en cualquier SO
./scripts/publicar.sh                   # genera publish/MyForest-windows.zip
```

El instalador `.exe` lo arma GitHub Actions, porque Inno Setup sólo corre en Windows. Hay dos flujos
en `.github/workflows/`:
- `tests.yml` corre los tests y compila la app en cada push.
- `release.yml` arma el instalador y el zip en un Windows de GitHub.

Para publicar una versión:

```bash
git tag v0.1.0
git push origin v0.1.0
```

En unos minutos aparece la Release `v0.1.0` con `MyForest-Setup-0.1.0.exe` y el zip. Para probar
sin publicar: pestaña **Actions → Instalador de Windows → Run workflow**. Los archivos quedan en
esa ejecución, en la sección «Artifacts».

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
