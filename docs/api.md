# API local de MyForest para Windows

La aplicación de escritorio levanta un servidor HTTP en `0.0.0.0:8765`. La misma interfaz web
(`src/MyForest.App/wwwroot/`) se muestra en la ventana del PC (WebView2) y en el navegador del
celular. El servidor es la única fuente de verdad: el temporizador corre en el PC y las dos
pantallas sólo consultan `/api/estado` una vez por segundo.

## Autenticación

Toda ruta `/api/*` exige el token de emparejamiento, en la cabecera `X-MyForest-Token` o en el
parámetro `?t=`. La interfaz lo recibe la primera vez en la URL (`/?t=<token>`), lo guarda en
`localStorage` y lo manda en cada pedido. Sin token, el servidor responde `401`.

## Convenciones

- JSON en `camelCase`; fechas en ISO 8601 UTC; identificadores en UUID con mayúsculas (como Swift).
- Los nombres de `tasks`, `sessions`, `todos` y `settings` son los del archivo `forest_data.json` de
  la versión macOS, para que los datos se puedan copiar entre ambas versiones.
- Un error responde `4xx` con `{"error": "<mensaje en español>"}`.

## Estado y datos

`GET /api/estado` (se consulta cada 1 s):

```json
{
  "ahora": "2026-12-17T15:00:00Z",
  "fase": "idle | focusing | onBreak",
  "subfase": "working | resting",
  "modo": "timer | stopwatch",
  "pomodoro": { "activo": false, "trabajoMin": 25, "descansoMin": 5, "bloqueRestanteSeg": 0 },
  "tareaId": "UUID", "todoId": "UUID | null", "especie": "pine",
  "minutos": 60,
  "totalSeg": 3600, "transcurridoSeg": 0, "restanteSeg": 3600,
  "progreso": 0.0,
  "etapa": "seed | sprout | sapling | youngTree | matureTree | withered",
  "enGracia": false, "graciaRestanteSeg": 0,
  "ultimaSesion": null,
  "bloqueo": {
    "activo": false,
    "categorias": [
      { "id": "redes", "nombre": "Redes sociales", "nivel": "bloqueado | friccion | permitido",
        "dominios": ["instagram.com"], "procesos": [] }
    ],
    "pases": [
      { "id": "UUID", "categoriaId": "video", "motivo": "texto",
        "estado": "esperando | listo | activo | vencido",
        "disponibleEn": "ISO", "venceEn": "ISO | null" }
    ],
    "pasesRestantes": 3, "esperaSeg": 60, "duracionPaseMin": 10,
    "motivoMinimo": 20,
    "hosts": { "ok": true, "error": null },
    "dns": { "ok": true, "error": null, "consultas": 0, "bloqueadas": 0 },
    "procesosCerrados": 0
  }
}
```

`ultimaSesion` es una sesión con la forma de `sessions[]` (abajo) o `null`.

`GET /api/datos` → `{ "tasks": [...], "sessions": [...], "todos": [...], "settings": {...} }`

- `tasks[]`: `id, name, colorHex, iconName, dailyGoalMinutes, weeklyGoalMinutes, isArchived, createdAt`.
  `iconName` es un nombre de SF Symbol de macOS (ver la tabla de íconos abajo).
- `sessions[]`: `id, taskId, todoItemId, todoTitleSnapshot, species, startTime, endTime,
  plannedDurationSeconds, actualDurationSeconds, workDurationSeconds, breakDurationSeconds,
  wasPomodoroMode, status ("completed" | "withered"), note`.
- `todos[]`: `id, title, projectId (= id de una task), isCompleted, createdAt, completedAt`.
- `settings`: `trackingMode ("Temporizador" | "Cronómetro"), defaultFocusMinutes, shortBreakMinutes,
  longBreakMinutes, pomodoroModeEnabled, pomodoroWorkMinutes, pomodoroBreakMinutes, soundEnabled,
  breakSoundEnabled, alwaysOnTop, selectedSpecies`.

## Foco

| Método y ruta | Cuerpo | Efecto |
|---|---|---|
| `POST /api/foco/iniciar` | `{ tareaId, todoId?, especie, minutos?, modo: "timer"\|"stopwatch", pomodoro?: { activo, trabajoMin, descansoMin } }` | Planta. Activa el bloqueo. |
| `POST /api/foco/cancelar` | — | Dentro de los 10 s de gracia cancela sin marchitar. Fuera de la gracia responde `409 {"error": ..., "requiereConfirmacion": true}`. |
| `POST /api/foco/rendirse` | — | Abandona: el árbol queda marchito. |
| `POST /api/foco/terminar` | — | Sólo en cronómetro: termina y planta. |
| `POST /api/foco/alternar` | — | Sin Pomodoro: alterna trabajo/descanso. |
| `POST /api/descanso/iniciar` | `{ minutos }` | Descanso (no bloquea). |
| `POST /api/descanso/terminar` | — | Vuelve a reposo. |
| `POST /api/sesiones/{id}/nota` | `{ nota }` | Nota de una sesión. |

Todas responden con el mismo cuerpo de `GET /api/estado`.

## Proyectos (tasks) y To-Do

| Método y ruta | Cuerpo |
|---|---|
| `POST /api/tareas` | `{ name, colorHex, iconName, dailyGoalMinutes, weeklyGoalMinutes }` |
| `PUT /api/tareas/{id}` | igual que arriba, más `isArchived` |
| `DELETE /api/tareas/{id}` | — (no se puede borrar la última; sus To-Do pasan a otro proyecto) |
| `POST /api/todos` | `{ title, projectId }` |
| `PUT /api/todos/{id}` | `{ title?, projectId? }` |
| `POST /api/todos/{id}/alternar` | — completa o reabre |
| `DELETE /api/todos/{id}` | — |
| `POST /api/todos/limpiar-completados` | — |

Responden con el cuerpo de `GET /api/datos`.

## Bloqueo

| Método y ruta | Cuerpo | Efecto |
|---|---|---|
| `GET /api/bloqueo/reglas` | — | `{ categorias: [...], esperaSeg, duracionPaseMin, pasesPorSesion, motivoMinimo, bloquearEnDescansoPomodoro }` |
| `PUT /api/bloqueo/reglas` | lo mismo | Guarda. **Durante una sesión de foco responde `409`**: las reglas no se aflojan a mitad de sesión. |
| `POST /api/bloqueo/pases` | `{ categoriaId, motivo }` | Pide un pase de emergencia. Sólo para categorías `friccion`; `motivo` con al menos `motivoMinimo` caracteres. Queda `esperando` durante `esperaSeg`. |
| `POST /api/bloqueo/pases/{id}/confirmar` | — | Cuando el pase está `listo`, lo activa por `duracionPaseMin`. |

Niveles:
- `bloqueado`: no hay pase; la única salida es rendirse (el árbol se marchita).
- `friccion`: se puede abrir con un pase de emergencia (motivo escrito, espera, confirmación,
  tiempo limitado y un máximo por sesión).
- `permitido`: nunca se bloquea.

## Conexión del celular

`GET /api/conexion` →

```json
{ "urlCelular": "http://192.168.1.20:8765/?t=...", "qrSvg": "<svg ...>",
  "ips": ["192.168.1.20"], "puerto": 8765, "dnsActivo": true,
  "tailscale": { "ip": "100.101.102.103", "url": "http://100.101.102.103:8765/?t=...", "qrSvg": "<svg ...>" } }
```

`urlCelular` y `qrSvg` sirven en la Wi-Fi de la casa. `tailscale` es `null` si Tailscale no está
activo en el PC; si lo está, su URL funciona desde cualquier red donde el celular tenga Tailscale
encendido.

## Íconos (SF Symbols → emoji)

| `iconName` | emoji |
|---|---|
| `chevron.left.forwardslash.chevron.right` | 💻 |
| `paintbrush.pointed.fill` | 🎨 |
| `book.closed.fill` | 📕 |
| `graduationcap.fill` | 🎓 |
| `laptopcomputer` | 🖥️ |
| `pencil.and.outline` | ✏️ |
| `lightbulb.fill` | 💡 |
| `briefcase.fill` | 💼 |
| `music.note` | 🎵 |
| `leaf.fill` | 🌿 |
