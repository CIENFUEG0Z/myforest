/* MyForest para Windows: interfaz web (vanilla, sin dependencias).
   El servidor es la fuente de verdad; aquí sólo se pinta lo que devuelve la API. */
'use strict';

/* ============================== Utilidades ============================== */

const TOKEN_KEY = 'myforest-token';
const VISTO_KEY = 'myforest-visto';

function lsGet(k) { try { return localStorage.getItem(k); } catch (e) { return null; } }
function lsSet(k, v) { try { localStorage.setItem(k, v); } catch (e) { /* sin almacenamiento */ } }

(function capturaToken() {
  try {
    const u = new URL(location.href);
    const t = u.searchParams.get('t');
    if (t) {
      lsSet(TOKEN_KEY, t);
      u.searchParams.delete('t');
      history.replaceState(null, '', u.pathname + (u.search || '') + u.hash);
    }
  } catch (e) { /* URL no analizable */ }
})();

function h(tag, props, ...hijos) {
  const el = document.createElement(tag);
  if (props) {
    for (const k of Object.keys(props)) {
      const v = props[k];
      if (v === null || v === undefined || v === false) continue;
      if (k === 'class') el.className = v;
      else if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2), v);
      else if (k === 'value' || k === 'checked' || k === 'disabled' || k === 'hidden' || k === 'selected') el[k] = v;
      else if (k === 'style' && typeof v === 'object') { for (const sk of Object.keys(v)) { if (sk.startsWith('--')) el.style.setProperty(sk, v[sk]); else el.style[sk] = v[sk]; } }
      else el.setAttribute(k, v === true ? '' : v);
    }
  }
  anexa(el, hijos);
  return el;
}
function anexa(el, hijos) {
  for (const c of hijos) {
    if (c === null || c === undefined || c === false) continue;
    if (Array.isArray(c)) anexa(el, c);
    else if (c instanceof Node) el.appendChild(c);
    else el.appendChild(document.createTextNode(String(c)));
  }
}
function vacia(el) { while (el.firstChild) el.removeChild(el.firstChild); }
function $(sel, raiz) { return (raiz || document).querySelector(sel); }
const pad2 = n => String(n).padStart(2, '0');

function fmtReloj(seg) {
  seg = Math.max(0, Math.floor(seg));
  const hh = Math.floor(seg / 3600), mm = Math.floor((seg % 3600) / 60), ss = seg % 60;
  return hh > 0 ? `${hh}:${pad2(mm)}:${pad2(ss)}` : `${pad2(mm)}:${pad2(ss)}`;
}
function fmtDur(seg) {
  const min = Math.round((seg || 0) / 60);
  if (min < 60) return `${min} min`;
  const hh = Math.floor(min / 60), mm = min % 60;
  return mm ? `${hh} h ${mm} min` : `${hh} h`;
}
function fmtMin(min) { return fmtDur(min * 60); }
function colorSeguro(c) { return /^#[0-9a-f]{3,8}$/i.test(c || '') ? c : '#2ECC71'; }
function slug(s) {
  return (s || '').toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
}

const ESPECIES = {
  pine: 'Pino Alpino', oak: 'Roble Frondoso', sakura: 'Cerezo Sakura',
  bamboo: 'Bambú Zen', lemon: 'Limonero', cedar: 'Cedro Dorado'
};
const ICONOS = {
  'chevron.left.forwardslash.chevron.right': '💻', 'paintbrush.pointed.fill': '🎨',
  'book.closed.fill': '📕', 'graduationcap.fill': '🎓', 'laptopcomputer': '🖥️',
  'pencil.and.outline': '✏️', 'lightbulb.fill': '💡', 'briefcase.fill': '💼',
  'music.note': '🎵', 'leaf.fill': '🌿'
};
const COLORES = ['#2ECC71', '#3498DB', '#F39C12', '#E74C3C', '#9B59B6', '#1ABC9C', '#EC7063', '#5D6D7E'];
const ETAPAS_TXT = {
  seed: 'Semilla', sprout: 'Brote', sapling: 'Arbolito', youngTree: 'Árbol joven',
  matureTree: 'Árbol maduro', withered: 'Marchito'
};
const NIVELES = { bloqueado: 'Bloqueado', friccion: 'Con fricción', permitido: 'Permitido' };
const emojiIcono = n => ICONOS[n] || '🌿';

/* ============================== Estado global ============================== */

const S = {
  estado: null, datos: null, reglas: null, reglasDraft: null, reglasDirty: false,
  conexion: null, offset: 0,
  tab: 'plantar', sucio: {}, pendiente: {},
  form: null,
  bosque: { rango: 'week', ancla: new Date(), proyecto: '', sel: null },
  proy: { rango: 'week', ancla: new Date() },
  todoFiltro: '',
  sinAcceso: false
};

/* ============================== API ============================== */

async function api(metodo, ruta, cuerpo) {
  const cab = { 'X-MyForest-Token': lsGet(TOKEN_KEY) || '' };
  const op = { method: metodo, headers: cab, cache: 'no-store' };
  if (cuerpo !== undefined) { cab['Content-Type'] = 'application/json'; op.body = JSON.stringify(cuerpo); }
  let r;
  try { r = await fetch(ruta, op); }
  catch (e) { setOnline(false); const er = new Error('Sin conexión con el PC'); er.red = true; throw er; }
  setOnline(true);
  let datos = null;
  try { datos = await r.json(); } catch (e) { /* sin cuerpo */ }
  if (r.status === 401) { mostrarSinAcceso(); const er = new Error('No autorizado'); er.status = 401; throw er; }
  if (!r.ok) {
    const er = new Error((datos && datos.error) || `Error ${r.status}`);
    er.status = r.status; er.data = datos; throw er;
  }
  return datos;
}

function setOnline(ok) { $('#aviso-red').hidden = ok; }

function mostrarSinAcceso() {
  S.sinAcceso = true;
  $('#app').hidden = true;
  $('#sin-acceso').hidden = false;
}

/* Mutación: llama, aplica la respuesta y refresca datos. Devuelve la respuesta o null. */
async function mut(metodo, ruta, cuerpo) {
  try {
    const r = await api(metodo, ruta, cuerpo);
    if (r && r.fase !== undefined && r.ahora !== undefined) applyEstado(r);
    else if (r && Array.isArray(r.tasks)) applyDatos(r);
    await cargaDatos();
    return r || {};
  } catch (e) {
    if (e.status !== 401) aviso(e.message, true);
    return null;
  }
}

/* ============================== Avisos y modales ============================== */

function aviso(texto, error) {
  const el = h('div', { class: 'aviso' + (error ? ' error' : '') }, texto);
  $('#avisos').appendChild(el);
  setTimeout(() => el.remove(), error ? 5000 : 2600);
}

function abrirModal(titulo, cuerpo, botones) {
  const previo = document.activeElement;
  const fondo = h('div', { class: 'modal-fondo', role: 'presentation' });
  const caja = h('div', { class: 'modal', role: 'dialog', 'aria-modal': 'true', 'aria-label': titulo },
    h('h2', null, titulo), cuerpo, h('div', { class: 'acciones' }, botones));
  fondo.appendChild(caja);
  const api_ = {
    cerrar() {
      document.removeEventListener('keydown', onKey, true);
      fondo.remove();
      if (previo && previo.focus) previo.focus();
      if (api_.alCerrar) api_.alCerrar();
    }
  };
  function onKey(ev) {
    if (ev.key === 'Escape') { ev.stopPropagation(); api_.cerrar(); }
    else if (ev.key === 'Tab') {
      const f = [...caja.querySelectorAll('button, input, select, textarea')].filter(x => !x.disabled);
      if (!f.length) return;
      const a = f[0], z = f[f.length - 1];
      if (ev.shiftKey && document.activeElement === a) { ev.preventDefault(); z.focus(); }
      else if (!ev.shiftKey && document.activeElement === z) { ev.preventDefault(); a.focus(); }
    }
  }
  document.addEventListener('keydown', onKey, true);
  fondo.addEventListener('mousedown', ev => { if (ev.target === fondo) api_.cerrar(); });
  $('#modal-raiz').appendChild(fondo);
  const primero = caja.querySelector('input, textarea, select') || caja.querySelector('.acciones button:last-child');
  if (primero) primero.focus();
  return api_;
}

function confirmar({ titulo, texto, ok, peligro }) {
  return new Promise(res => {
    let m, listo = false;
    const fin = v => { if (!listo) { listo = true; res(v); } };
    m = abrirModal(titulo, h('p', null, texto), [
      h('button', { class: 'btn', type: 'button', onclick: () => { fin(false); m.cerrar(); } }, 'Volver'),
      h('button', { class: 'btn ' + (peligro ? 'peligro' : 'pri'), type: 'button', onclick: () => { fin(true); m.cerrar(); } }, ok || 'Aceptar')
    ]);
    m.alCerrar = () => fin(false);
  });
}

/* ============================== Sonidos (WebAudio) ============================== */

let audio = null;
function desbloqueaAudio() {
  if (audio) { if (audio.state === 'suspended') audio.resume(); return; }
  try { const C = window.AudioContext || window.webkitAudioContext; if (C) audio = new C(); } catch (e) { audio = null; }
}
['pointerdown', 'keydown', 'touchstart'].forEach(ev => document.addEventListener(ev, desbloqueaAudio, { passive: true }));

function sonido(tipo) {
  if (!audio || !S.datos || !S.datos.settings || !S.datos.settings.soundEnabled) return;
  const notas = {
    plantar: [[392, 0, .14], [523, .12, .22]],
    completar: [[523, 0, .16], [659, .15, .16], [784, .30, .34]],
    marchitar: [[330, 0, .22], [262, .22, .22], [196, .44, .45]]
  }[tipo];
  if (!notas) return;
  const t0 = audio.currentTime + .02;
  for (const [f, ini, dur] of notas) {
    const o = audio.createOscillator(), g = audio.createGain();
    o.type = tipo === 'marchitar' ? 'triangle' : 'sine';
    o.frequency.value = f;
    g.gain.setValueAtTime(0, t0 + ini);
    g.gain.linearRampToValueAtTime(.18, t0 + ini + .02);
    g.gain.exponentialRampToValueAtTime(.001, t0 + ini + dur);
    o.connect(g); g.connect(audio.destination);
    o.start(t0 + ini); o.stop(t0 + ini + dur + .05);
  }
}

/* ============================== Árboles SVG (arte propio) ============================== */

const PAL = {
  pine:   { tr: '#6b4a2f', f: ['#2c6446', '#37805a', '#48996b'] },
  oak:    { tr: '#7a5230', f: ['#4b8438', '#63a046', '#7fba58'] },
  sakura: { tr: '#6e4a3a', f: ['#e496ae', '#f0b4c6', '#f8d4de'] },
  bamboo: { tr: '#6f9a3a', f: ['#4e7d24', '#8ab34a', '#a8cc66'] },
  lemon:  { tr: '#7c5a36', f: ['#538f40', '#6fae52', '#8cc46a'] },
  cedar:  { tr: '#7b5a2f', f: ['#a0832a', '#c2a03c', '#ddc066'] }
};

function copaMadura(esp) {
  const P = PAL[esp] || PAL.pine, f = P.f;
  const c = (x, y, r, col) => `<circle cx="${x}" cy="${y}" r="${r}" fill="${col}"/>`;
  switch (esp) {
    case 'oak':
      return `<path d="M44 108 L46 66 L54 66 L56 108Z" fill="${P.tr}"/>` +
        c(31, 64, 17, f[0]) + c(69, 64, 17, f[0]) + c(50, 60, 22, f[0]) +
        c(38, 46, 19, f[1]) + c(62, 46, 19, f[1]) + c(50, 34, 17, f[2]) + c(44, 30, 7, f[2]);
    case 'sakura':
      return `<path d="M45 108 C46 92 43 82 36 70 L42 66 C48 74 52 82 54 92 C55 98 55 103 56 108Z" fill="${P.tr}"/>` +
        c(30, 56, 16, f[0]) + c(70, 56, 16, f[0]) + c(50, 52, 22, f[0]) +
        c(40, 38, 18, f[1]) + c(62, 38, 17, f[1]) + c(50, 28, 14, f[2]) +
        c(34, 50, 3, '#fff') + c(60, 44, 3, '#fff') + c(48, 62, 3, '#fff') + c(68, 58, 3, '#fff') +
        c(30, 104, 2.5, f[1]) + c(72, 106, 2.5, f[1]) + c(60, 109, 2, f[2]);
    case 'bamboo': {
      let s = '';
      for (const [x, top] of [[36, 36], [50, 12], [64, 28]]) {
        s += `<rect x="${x - 3}" y="${top}" width="6" height="${108 - top}" rx="3" fill="${f[1]}"/>`;
        for (let y = 100; y > top + 6; y -= 15) s += `<line x1="${x - 3}" y1="${y}" x2="${x + 3}" y2="${y}" stroke="${f[0]}" stroke-width="2"/>`;
        s += `<ellipse cx="${x + 10}" cy="${top + 6}" rx="10" ry="3.6" fill="${f[2]}" transform="rotate(-28 ${x + 10} ${top + 6})"/>` +
             `<ellipse cx="${x - 10}" cy="${top + 16}" rx="10" ry="3.6" fill="${f[0]}" transform="rotate(28 ${x - 10} ${top + 16})"/>` +
             `<ellipse cx="${x + 9}" cy="${top + 28}" rx="9" ry="3.2" fill="${f[2]}" transform="rotate(-20 ${x + 9} ${top + 28})"/>`;
      }
      return s;
    }
    case 'lemon':
      return `<rect x="46" y="70" width="8" height="38" rx="2" fill="${P.tr}"/>` +
        c(50, 52, 30, f[0]) + c(36, 58, 18, f[1]) + c(64, 58, 18, f[1]) + c(50, 36, 18, f[2]) +
        [[38, 48], [60, 60], [50, 38], [67, 44], [33, 64], [52, 70]].map(([x, y]) =>
          `<ellipse cx="${x}" cy="${y}" rx="5" ry="3.8" fill="#f4d03f" stroke="#c9a30c" stroke-width=".8"/>`).join('');
    case 'cedar':
      return `<rect x="46" y="94" width="8" height="14" rx="2" fill="${P.tr}"/>` +
        `<polygon points="50,52 14,100 86,100" fill="${f[0]}"/>` +
        `<polygon points="50,32 20,76 80,76" fill="${f[1]}"/>` +
        `<polygon points="50,6 32,40 68,40" fill="${f[2]}"/>` +
        `<polygon points="50,6 50,40 68,40" fill="#fff" opacity=".12"/>`;
    default: // pine
      return `<rect x="47" y="82" width="6" height="26" rx="2" fill="${P.tr}"/>` +
        `<polygon points="50,46 14,92 86,92" fill="${f[0]}"/>` +
        `<polygon points="50,28 20,70 80,70" fill="${f[1]}"/>` +
        `<polygon points="50,10 27,48 73,48" fill="${f[2]}"/>`;
  }
}

function arbolInterior(esp, etapa) {
  const P = PAL[esp] || PAL.pine;
  const sombra = '<ellipse cx="50" cy="108" rx="28" ry="6" fill="#000" opacity=".16"/>';
  const escala = s => `<g transform="translate(50 108) scale(${s}) translate(-50 -108)">${copaMadura(esp)}</g>`;
  const monte = '<ellipse cx="50" cy="105" rx="24" ry="7" fill="#7a5a3a"/><ellipse cx="46" cy="103" rx="9" ry="2.5" fill="#92714b" opacity=".7"/>';
  switch (etapa) {
    case 'seed':
      return sombra + monte + '<ellipse cx="50" cy="99" rx="4.5" ry="6" fill="#c9a066"/><path d="M48 96 q2 -2 4 0" stroke="#8a6a3a" fill="none" stroke-width="1"/>';
    case 'sprout':
      return sombra + monte +
        `<path d="M50 103 C50 96 50 92 50 86" stroke="${P.f[0]}" stroke-width="3" fill="none" stroke-linecap="round"/>` +
        `<ellipse cx="41" cy="86" rx="9" ry="4.2" fill="${P.f[1]}" transform="rotate(-32 41 86)"/>` +
        `<ellipse cx="59" cy="83" rx="9" ry="4.2" fill="${P.f[2]}" transform="rotate(32 59 83)"/>`;
    case 'sapling': return sombra + escala(.45);
    case 'youngTree': return sombra + escala(.72);
    case 'withered':
      return '<ellipse cx="50" cy="108" rx="28" ry="6" fill="#000" opacity=".14"/>' +
        '<path d="M45 108 L48 62 L53 62 L56 108Z" fill="#7b6a58"/>' +
        '<path d="M50 80 L32 60 M51 72 L70 52 M50 64 L40 40 M52 66 L62 38 M32 60 L26 62 M70 52 L76 56" stroke="#7b6a58" stroke-width="3.6" stroke-linecap="round" fill="none"/>' +
        '<path d="M40 40 L36 34 M62 38 L66 33" stroke="#7b6a58" stroke-width="2.4" stroke-linecap="round" fill="none"/>' +
        '<ellipse cx="30" cy="68" rx="4" ry="2.4" fill="#b58b45" transform="rotate(40 30 68)"/>' +
        '<ellipse cx="72" cy="60" rx="4" ry="2.4" fill="#a67c3a" transform="rotate(-30 72 60)"/>' +
        '<ellipse cx="38" cy="102" rx="4" ry="2" fill="#b58b45"/><ellipse cx="64" cy="105" rx="4" ry="2" fill="#a67c3a"/><ellipse cx="52" cy="110" rx="3" ry="1.6" fill="#b58b45"/>';
    default: return sombra + escala(1); // matureTree
  }
}
function arbolSVG(esp, etapa, clase) {
  const nombre = `${ESPECIES[esp] || 'Árbol'}: ${ETAPAS_TXT[etapa] || ''}`;
  return `<svg viewBox="0 0 100 120" class="${clase || ''}" role="img" aria-label="${nombre}">${arbolInterior(esp, etapa)}</svg>`;
}

/* ============================== Datos y estado ============================== */

const tareas = () => (S.datos ? S.datos.tasks : []);
const tareaPor = id => tareas().find(t => t.id === id);
const activas = () => tareas().filter(t => !t.isArchived);

function applyDatos(d) {
  S.datos = d;
  inicializaForm();
  marcaSucio('plantar', 'todo', 'bosque', 'proyectos');
  refrescaVisible();
}

let cargandoDatos = false, otraVez = false;
async function cargaDatos() {
  if (cargandoDatos) { otraVez = true; return; }
  cargandoDatos = true;
  try { applyDatos(await api('GET', '/api/datos')); }
  catch (e) { /* api() ya señaló la red o el 401 */ }
  finally { cargandoDatos = false; if (otraVez) { otraVez = false; cargaDatos(); } }
}

function marcaSucio(...tabs) { for (const t of tabs) S.sucio[t] = true; }

function refrescaVisible() {
  const t = S.tab;
  if (t === 'plantar') { renderPlantarForm(); renderPlantar(); }
  else if (S.sucio[t]) {
    if (t === 'todo') renderTodo();
    else if (t === 'bosque') renderBosque();
    else if (t === 'proyectos') renderProyectos();
    else if (t === 'bloqueo') { renderBloqueoTodo(); }
  }
  S.sucio[t] = false;
}

let prevEstado = null;
function applyEstado(e) {
  const prev = S.estado;
  S.estado = e;
  S.offset = Date.parse(e.ahora) - Date.now();
  if (prev && (e.ultimaSesion && (!prev.ultimaSesion || prev.ultimaSesion.id !== e.ultimaSesion.id))) {
    sonido(e.ultimaSesion.status === 'withered' ? 'marchitar' : 'completar');
    cargaDatos();
  } else if (prev && prev.fase !== e.fase) cargaDatos();
  if (!prev || prev.bloqueo.activo !== e.bloqueo.activo) {
    $('#insignia-bloqueo').hidden = !e.bloqueo.activo;
    if (S.reglasDirty && e.bloqueo.activo) { S.reglasDirty = false; S.reglasDraft = null; }
    if (!S.reglasDirty) S.reglas = null;
    marcaSucio('bloqueo');
  }
  prevEstado = prev;
  fijaAnclaReloj();
  if (S.tab === 'plantar') renderPlantar();
  if (S.tab === 'bloqueo') renderBloqueoTick();
  document.title = e.fase !== 'idle' ? `${fmtReloj(relojBase(e).seg)} · MyForest` : 'MyForest';
}

let sondeando = false;
async function sondeaEstado() {
  if (sondeando || S.sinAcceso || document.hidden) return;
  sondeando = true;
  try { applyEstado(await api('GET', '/api/estado')); }
  catch (e) { /* aviso ya mostrado */ }
  finally { sondeando = false; }
}

const ahoraServidor = () => Date.now() + S.offset;

/* ============================== Plantar ============================== */

const PRESETS = [15, 25, 45, 60, 90];
const PL = {}; // referencias a nodos de Plantar
let plListo = false;
let ancla = { t: 0, seg: 0, dir: 0 };

function inicializaForm() {
  if (S.form || !S.datos) return;
  const st = S.datos.settings || {};
  const act = activas();
  S.form = {
    tareaId: act.length ? act[0].id : '',
    todoId: '',
    especie: ESPECIES[st.selectedSpecies] ? st.selectedSpecies : 'pine',
    minutos: st.defaultFocusMinutes || 25,
    modo: st.trackingMode === 'Cronómetro' ? 'stopwatch' : 'timer',
    pomo: !!st.pomodoroModeEnabled,
    trabajo: st.pomodoroWorkMinutes || 25,
    descanso: st.pomodoroBreakMinutes || 5
  };
}

function construyePlantar() {
  const v = $('#vista-plantar');
  PL.arbol = h('div', { id: 'pl-arbol' });
  PL.reloj = h('div', { class: 'reloj', role: 'timer', 'aria-live': 'off' }, '00:00');
  PL.sub = h('div', { class: 'reloj-sub' });
  PL.prog = h('i');
  PL.barra = h('div', { class: 'barra', role: 'progressbar', 'aria-valuemin': '0', 'aria-valuemax': '100' }, PL.prog);
  PL.acciones = h('div', { class: 'acciones' });
  PL.ultima = h('div', { id: 'pl-ultima' });
  PL.escena = h('div', { class: 'tarjeta escena' }, PL.arbol, PL.reloj, PL.sub, PL.barra, PL.acciones);

  PL.selTarea = h('select', { 'aria-label': 'Proyecto', onchange: () => { S.form.tareaId = PL.selTarea.value; S.form.todoId = ''; renderPlantarForm(); } });
  PL.selTodo = h('select', { 'aria-label': 'To-Do', onchange: () => { S.form.todoId = PL.selTodo.value; } });
  PL.especies = h('div', { class: 'especies' }, Object.keys(ESPECIES).map(k =>
    h('button', {
      type: 'button', class: 'especie', 'data-esp': k,
      onclick: () => { S.form.especie = k; renderPlantarForm(); renderPlantar(); }
    }, h('span', { 'data-svg': k }), ESPECIES[k])));
  PL.especies.querySelectorAll('[data-svg]').forEach(s => { s.innerHTML = arbolSVG(s.dataset.svg, 'matureTree'); });
  PL.modoSeg = h('div', { class: 'segmentado', role: 'group', 'aria-label': 'Modo' },
    h('button', { type: 'button', 'data-modo': 'timer', onclick: () => { S.form.modo = 'timer'; renderPlantarForm(); renderPlantar(); } }, 'Temporizador'),
    h('button', { type: 'button', 'data-modo': 'stopwatch', onclick: () => { S.form.modo = 'stopwatch'; renderPlantarForm(); renderPlantar(); } }, 'Cronómetro'));
  PL.presets = h('div', { class: 'chips' }, PRESETS.map(m =>
    h('button', { type: 'button', class: 'chip-btn', 'data-min': m, 'aria-label': m + ' minutos', onclick: () => { S.form.minutos = m; PL.min.value = m; renderPlantarForm(); renderPlantar(); } }, m)));
  PL.min = h('input', {
    type: 'number', min: '1', max: '600', step: '1', inputmode: 'numeric', 'aria-label': 'Minutos',
    oninput: () => { const n = parseInt(PL.min.value, 10); if (n >= 1 && n <= 600) { S.form.minutos = n; marcaPresets(); renderPlantar(); } }
  });
  PL.bloqueMin = h('div', { class: 'minutos' }, PL.presets,
    h('label', { class: 'otro-min', title: 'De 1 a 600 minutos' }, PL.min, h('span', { class: 'peq muted' }, 'min')));
  PL.pomoChk = h('input', { type: 'checkbox', onchange: () => { S.form.pomo = PL.pomoChk.checked; renderPlantarForm(); } });
  PL.trabajo = h('input', { type: 'number', min: '1', max: '600', inputmode: 'numeric', oninput: () => { const n = parseInt(PL.trabajo.value, 10); if (n >= 1) S.form.trabajo = n; } });
  PL.descanso = h('input', { type: 'number', min: '1', max: '600', inputmode: 'numeric', oninput: () => { const n = parseInt(PL.descanso.value, 10); if (n >= 1) S.form.descanso = n; } });
  PL.pomoCampos = h('div', { class: 'grid2' },
    h('label', { class: 'campo' }, h('span', null, 'Trabajo (min)'), PL.trabajo),
    h('label', { class: 'campo' }, h('span', null, 'Descanso (min)'), PL.descanso));
  PL.btnPlantar = h('button', { type: 'button', class: 'btn pri grande bloque', onclick: plantar }, '🌱 Plantar');
  PL.form = h('div', { class: 'tarjeta', id: 'pl-form' },
    h('div', { class: 'grid2' },
      h('label', { class: 'campo' }, h('span', null, 'Proyecto'), PL.selTarea),
      h('label', { class: 'campo' }, h('span', null, 'To-Do (opcional)'), PL.selTodo)),
    PL.especies,
    h('div', { class: 'fila sep' }, PL.modoSeg,
      h('label', { class: 'fila pomo', title: 'Alterna trabajo y descanso' }, PL.pomoChk, h('span', null, 'Pomodoro'))),
    PL.bloqueMin, PL.pomoCampos, PL.btnPlantar);
  PL.grid = h('div', { class: 'plantar-grid' }, h('div', { class: 'plantar-izq' }, PL.escena, PL.ultima), PL.form);
  v.appendChild(PL.grid);
  plListo = true;
}

function marcaPresets() {
  PL.presets.querySelectorAll('button').forEach(b => b.classList.toggle('on', +b.dataset.min === S.form.minutos));
}

function opcionesSelect(sel, items, valor) {
  const sig = items.map(i => i[0] + '|' + i[1]).join('\n');
  if (sel._sig !== sig) {
    sel._sig = sig;
    vacia(sel);
    for (const [v, t] of items) sel.appendChild(h('option', { value: v }, t));
  }
  sel.value = valor;
}

function renderPlantarForm() {
  if (!plListo || !S.form || !S.datos) return;
  const f = S.form, act = activas();
  if (!act.find(t => t.id === f.tareaId)) { f.tareaId = act.length ? act[0].id : ''; f.todoId = ''; }
  opcionesSelect(PL.selTarea, act.map(t => [t.id, `${emojiIcono(t.iconName)} ${t.name}`]), f.tareaId);
  const pend = S.datos.todos.filter(t => t.projectId === f.tareaId && !t.isCompleted);
  if (f.todoId && !pend.find(t => t.id === f.todoId)) f.todoId = '';
  opcionesSelect(PL.selTodo, [['', 'Sin To-Do'], ...pend.map(t => [t.id, t.title])], f.todoId);
  PL.especies.querySelectorAll('.especie').forEach(b => b.classList.toggle('on', b.dataset.esp === f.especie));
  PL.modoSeg.querySelectorAll('button').forEach(b => b.classList.toggle('on', b.dataset.modo === f.modo));
  PL.bloqueMin.hidden = f.modo !== 'timer';
  marcaPresets();
  if (document.activeElement !== PL.min) PL.min.value = f.minutos;
  PL.pomoChk.checked = f.pomo;
  PL.pomoCampos.hidden = !f.pomo;
  if (document.activeElement !== PL.trabajo) PL.trabajo.value = f.trabajo;
  if (document.activeElement !== PL.descanso) PL.descanso.value = f.descanso;
  PL.btnPlantar.disabled = !f.tareaId;
}

async function plantar() {
  const f = S.form;
  if (!f || !f.tareaId) { aviso('Primero crea un proyecto.', true); return; }
  const cuerpo = { tareaId: f.tareaId, especie: f.especie, modo: f.modo };
  if (f.todoId) cuerpo.todoId = f.todoId;
  if (f.modo === 'timer') {
    const m = parseInt(PL.min.value, 10);
    if (!(m >= 1 && m <= 600)) { aviso('Los minutos deben estar entre 1 y 600.', true); return; }
    cuerpo.minutos = m;
  }
  if (f.pomo) {
    const tr = parseInt(PL.trabajo.value, 10), de = parseInt(PL.descanso.value, 10);
    if (!(tr >= 1 && de >= 1)) { aviso('Revisa los minutos de trabajo y descanso.', true); return; }
    cuerpo.pomodoro = { activo: true, trabajoMin: tr, descansoMin: de };
  } else cuerpo.pomodoro = { activo: false, trabajoMin: f.trabajo, descansoMin: f.descanso };
  desbloqueaAudio();
  const r = await mut('POST', '/api/foco/iniciar', cuerpo);
  if (r) sonido('plantar');
}

function relojBase(e) {
  if (e.fase === 'focusing') {
    if (e.modo === 'stopwatch') return { seg: e.transcurridoSeg, dir: 1 };
    if (e.pomodoro && e.pomodoro.activo) return { seg: e.pomodoro.bloqueRestanteSeg, dir: -1 };
    return { seg: e.restanteSeg, dir: -1 };
  }
  if (e.fase === 'onBreak') return { seg: e.restanteSeg, dir: -1 };
  return { seg: 0, dir: 0 };
}
function fijaAnclaReloj() {
  const b = relojBase(S.estado);
  ancla = { t: performance.now(), seg: b.seg, dir: b.dir };
}
function pintaReloj() {
  if (!plListo || S.tab !== 'plantar' || !S.estado) return;
  const e = S.estado;
  let txt;
  if (e.fase === 'idle') {
    const f = S.form;
    txt = f && f.modo === 'stopwatch' ? '00:00' : fmtReloj((f ? f.minutos : 25) * 60);
  } else {
    const dt = Math.min(1.5, (performance.now() - ancla.t) / 1000);
    const v = ancla.dir < 0 ? Math.max(0, Math.ceil(ancla.seg - dt)) : Math.floor(ancla.seg + dt);
    txt = fmtReloj(v);
  }
  if (PL.reloj.textContent !== txt) PL.reloj.textContent = txt;
}
setInterval(pintaReloj, 250);

let arbolClave = '';
let accionesSig = '';
let ultimaId = '';

function renderPlantar() {
  if (!plListo || !S.estado) return;
  const e = S.estado, f = S.form;
  const idle = e.fase === 'idle';
  PL.form.hidden = !idle;
  PL.grid.classList.toggle('en-foco', !idle);
  // Árbol
  const esp = idle ? (f ? f.especie : 'pine') : e.especie;
  const etapa = e.etapa || 'seed';
  const clave = esp + '|' + etapa;
  if (clave !== arbolClave) { arbolClave = clave; PL.arbol.innerHTML = arbolSVG(esp, etapa, 'arbol-grande'); }
  pintaReloj();
  // Subtítulo y progreso
  const tarea = tareaPor(e.tareaId);
  if (idle) {
    PL.sub.textContent = 'Elige qué vas a hacer y planta tu árbol.';
    PL.barra.hidden = true;
  } else {
    let t;
    if (e.fase === 'onBreak') t = 'Descanso (el bloqueo está en pausa)';
    else if (e.subfase === 'resting') t = 'Descansando dentro de la sesión';
    else t = 'Enfocado';
    if (tarea) t += ` · ${emojiIcono(tarea.iconName)} ${tarea.name}`;
    if (e.fase === 'focusing' && e.pomodoro && e.pomodoro.activo) t += ` · Total restante ${fmtReloj(e.restanteSeg)}`;
    if (e.fase === 'focusing' && e.modo === 'stopwatch') t += ' · Cronómetro';
    PL.sub.textContent = t;
    PL.barra.hidden = e.modo === 'stopwatch' && e.fase === 'focusing';
    const p = Math.max(0, Math.min(1, e.progreso || 0));
    PL.prog.style.width = (p * 100).toFixed(1) + '%';
    PL.barra.setAttribute('aria-valuenow', String(Math.round(p * 100)));
  }
  // Acciones (sólo se reconstruyen si cambian)
  const sig = [e.fase, e.subfase, e.modo, e.pomodoro && e.pomodoro.activo, e.enGracia].join('|');
  if (sig !== accionesSig) { accionesSig = sig; construyeAcciones(e); }
  const g = $('#pl-gracia');
  if (g) g.textContent = e.graciaRestanteSeg;
  renderUltima();
  // El resumen de la última sesión ocupa el lugar del árbol: ya trae el suyo.
  PL.escena.hidden = !!ultimaId;
  PL.grid.classList.toggle('con-resumen', !!ultimaId);
}

function construyeAcciones(e) {
  vacia(PL.acciones);
  const A = PL.acciones;
  if (e.fase === 'focusing') {
    if (e.modo === 'stopwatch') A.appendChild(h('button', { type: 'button', class: 'btn pri grande', onclick: () => mut('POST', '/api/foco/terminar') }, '🌳 Terminar y plantar'));
    if (!(e.pomodoro && e.pomodoro.activo))
      A.appendChild(h('button', { type: 'button', class: 'btn', onclick: () => mut('POST', '/api/foco/alternar') },
        e.subfase === 'resting' ? '↩ Volver al trabajo' : '☕ Tomar un descanso'));
    if (e.enGracia) A.appendChild(h('button', { type: 'button', class: 'btn', onclick: cancelarFoco }, 'Cancelar (', h('span', { id: 'pl-gracia' }, e.graciaRestanteSeg), ' s)'));
    else A.appendChild(h('button', { type: 'button', class: 'btn peligro', onclick: rendirse }, 'Rendirse'));
  } else if (e.fase === 'onBreak') {
    A.appendChild(h('button', { type: 'button', class: 'btn pri', onclick: () => mut('POST', '/api/descanso/terminar') }, 'Terminar descanso'));
  }
}

async function cancelarFoco() {
  try {
    const r = await api('POST', '/api/foco/cancelar');
    applyEstado(r); cargaDatos();
  } catch (er) {
    if (er.status === 409 && er.data && er.data.requiereConfirmacion) rendirse();
    else if (er.status !== 401) aviso(er.message, true);
  }
}
async function rendirse() {
  const ok = await confirmar({
    titulo: '¿Rendirte?',
    texto: 'Si te rindes, el árbol se marchitará y quedará así en tu bosque. Esto no se puede deshacer.',
    ok: 'Sí, rendirme', peligro: true
  });
  if (ok) await mut('POST', '/api/foco/rendirse');
}

function dejaVisto(id) { lsSet(VISTO_KEY, id); }
function renderUltima() {
  const e = S.estado, s = e.ultimaSesion;
  let mostrar = !!s && e.fase === 'idle' && lsGet(VISTO_KEY) !== s.id;
  if (mostrar && ultimaId !== s.id && !PL._vista) {
    // al cargar la página con una sesión vieja no se muestra
    if (Date.parse(s.endTime) < Date.now() - 10 * 60 * 1000) { dejaVisto(s.id); mostrar = false; }
  }
  if (!mostrar) { if (ultimaId) { vacia(PL.ultima); ultimaId = ''; } PL._vista = true; return; }
  PL._vista = true;
  if (ultimaId === s.id) return;
  ultimaId = s.id;
  const marchito = s.status === 'withered';
  const tarea = tareaPor(s.taskId);
  const st = (S.datos && S.datos.settings) || {};
  const nota = h('textarea', { 'aria-label': 'Nota de la sesión', placeholder: 'Escribe una nota sobre esta sesión…', maxlength: '2000' });
  nota.value = s.note || '';
  const iniciaDescanso = min => mut('POST', '/api/descanso/iniciar', { minutos: min });
  vacia(PL.ultima);
  PL.ultima.appendChild(h('div', { class: 'tarjeta nota-sesion' },
    h('div', { class: 'detalle-arbol' },
      h('div', { 'data-svg': 1 }),
      h('div', { class: 'crece' },
        h('h2', null, marchito ? 'Tu árbol se marchitó' : '¡Árbol plantado!'),
        h('p', { class: 'muted' }, `${ESPECIES[s.species] || 'Árbol'} · ${tarea ? tarea.name : 'Proyecto'} · ${fmtDur(s.actualDurationSeconds)}`,
          s.todoTitleSnapshot ? ` · ${s.todoTitleSnapshot}` : ''))),
    h('label', { class: 'campo' }, h('span', null, 'Nota'), nota),
    h('div', { class: 'fila' },
      h('button', { type: 'button', class: 'btn pri chico', onclick: async () => { const r = await mut('POST', `/api/sesiones/${s.id}/nota`, { nota: nota.value }); if (r) aviso('Nota guardada'); } }, 'Guardar nota'),
      h('button', { type: 'button', class: 'btn chico', onclick: () => iniciaDescanso(st.shortBreakMinutes || 5) }, `☕ Descanso corto (${st.shortBreakMinutes || 5} min)`),
      h('button', { type: 'button', class: 'btn chico', onclick: () => iniciaDescanso(st.longBreakMinutes || 15) }, `🛋️ Descanso largo (${st.longBreakMinutes || 15} min)`),
      h('button', { type: 'button', class: 'btn chico fantasma', onclick: () => { dejaVisto(s.id); ultimaId = ''; vacia(PL.ultima); renderPlantar(); } }, 'Cerrar'))));
  PL.ultima.querySelector('[data-svg]').innerHTML = arbolSVG(s.species, marchito ? 'withered' : 'matureTree');
  PL.ultima.querySelector('[data-svg]').style.width = '64px';
}

/* ============================== To-Do ============================== */

const TD = {};
let tdListo = false;
let tdEditando = null; // id del To-Do en edición

function tiempoPorTodo() {
  const m = {};
  for (const s of S.datos.sessions) if (s.todoItemId) m[s.todoItemId] = (m[s.todoItemId] || 0) + (s.actualDurationSeconds || 0);
  return m;
}

function construyeTodo() {
  const v = $('#vista-todo');
  TD.filtro = h('select', { 'aria-label': 'Filtrar por proyecto', onchange: () => { S.todoFiltro = TD.filtro.value; renderTodo(true); } });
  TD.nuevo = h('input', { type: 'text', placeholder: 'Nuevo To-Do…', maxlength: '200', 'aria-label': 'Título del nuevo To-Do' });
  TD.proy = h('select', { 'aria-label': 'Proyecto del nuevo To-Do' });
  TD.form = h('form', {
    class: 'tarjeta', onsubmit: async ev => {
      ev.preventDefault();
      const titulo = TD.nuevo.value.trim();
      if (!titulo) return;
      const pid = TD.proy.value || S.todoFiltro;
      if (!pid) { aviso('Primero crea un proyecto.', true); return; }
      TD.nuevo.value = '';
      await mut('POST', '/api/todos', { title: titulo, projectId: pid });
      TD.nuevo.focus();
    }
  },
    h('div', { class: 'nuevo-todo' }, TD.nuevo, TD.proy,
      h('button', { type: 'submit', class: 'btn pri' }, 'Agregar')));
  TD.lista = h('div', { class: 'tarjeta lista-todo' });
  TD.limpiar = h('button', { type: 'button', class: 'btn chico', onclick: limpiaCompletados }, 'Limpiar completados');
  v.appendChild(h('div', { class: 'fila sep', style: { marginBottom: '.8rem' } },
    h('h2', { style: { margin: 0 } }, 'To-Do'),
    h('div', { class: 'fila' }, TD.filtro, TD.limpiar)));
  v.appendChild(TD.form);
  v.appendChild(TD.lista);
  TD.lista.addEventListener('focusout', () => {
    setTimeout(() => { if (S.pendiente.todo && !enEdicion(TD.lista)) { S.pendiente.todo = false; renderTodo(true); } }, 0);
  });
  tdListo = true;
}

function enEdicion(raiz) {
  const a = document.activeElement;
  return !!a && raiz.contains(a) && /^(INPUT|TEXTAREA|SELECT)$/.test(a.tagName);
}

async function limpiaCompletados() {
  const n = S.datos.todos.filter(t => t.isCompleted).length;
  if (!n) { aviso('No hay To-Do completados.'); return; }
  const ok = await confirmar({ titulo: 'Limpiar completados', texto: `Se borrarán ${n} To-Do completados.`, ok: 'Limpiar', peligro: true });
  if (ok) await mut('POST', '/api/todos/limpiar-completados');
}

function renderTodo(forzar) {
  if (!tdListo || !S.datos) return;
  const act = activas();
  opcionesSelect(TD.filtro, [['', 'Todos los proyectos'], ...act.map(t => [t.id, `${emojiIcono(t.iconName)} ${t.name}`])], S.todoFiltro);
  opcionesSelect(TD.proy, act.map(t => [t.id, `${emojiIcono(t.iconName)} ${t.name}`]), S.todoFiltro || (TD.proy.value || (act[0] && act[0].id) || ''));
  TD.limpiar.disabled = !S.datos.todos.some(t => t.isCompleted);
  if (!forzar && enEdicion(TD.lista)) { S.pendiente.todo = true; return; }
  const tiempos = tiempoPorTodo();
  const visibles = S.datos.todos.filter(t => !S.todoFiltro || t.projectId === S.todoFiltro);
  vacia(TD.lista);
  if (!visibles.length) { TD.lista.appendChild(h('div', { class: 'vacio' }, 'Sin To-Do todavía. Agrega el primero arriba.')); return; }
  const porProy = new Map();
  for (const t of visibles) { if (!porProy.has(t.projectId)) porProy.set(t.projectId, []); porProy.get(t.projectId).push(t); }
  const ordenProy = [...porProy.keys()].sort((a, b) => {
    const ia = tareas().findIndex(x => x.id === a), ib = tareas().findIndex(x => x.id === b);
    return ia - ib;
  });
  for (const pid of ordenProy) {
    const p = tareaPor(pid);
    const grupo = h('div', { class: 'grupo-todo' });
    TD.lista.appendChild(grupo);
    if (!S.todoFiltro) grupo.appendChild(h('h3', { class: 'grupo-titulo' },
      h('span', { class: 'punto', style: { background: colorSeguro(p && p.colorHex) } }), p ? `${emojiIcono(p.iconName)} ${p.name}` : 'Proyecto'));
    const items = porProy.get(pid).slice().sort((a, b) => (a.isCompleted - b.isCompleted) || String(a.createdAt).localeCompare(String(b.createdAt)));
    for (const t of items) grupo.appendChild(filaTodo(t, tiempos[t.id]));
  }
}

function filaTodo(t, seg) {
  const titulo = (tdEditando === t.id)
    ? (() => {
        const inp = h('input', { type: 'text', value: t.title, maxlength: '200', 'aria-label': 'Editar título' });
        const guardar = async () => {
          const nuevo = inp.value.trim();
          tdEditando = null;
          if (nuevo && nuevo !== t.title) await mut('PUT', `/api/todos/${t.id}`, { title: nuevo });
          else renderTodo(true);
        };
        inp.addEventListener('keydown', ev => {
          if (ev.key === 'Enter') { ev.preventDefault(); inp.onblur = null; guardar(); }
          else if (ev.key === 'Escape') { inp.onblur = null; tdEditando = null; renderTodo(true); }
        });
        inp.onblur = guardar;
        setTimeout(() => { inp.focus(); inp.select(); }, 0);
        return h('div', { class: 'crece' }, inp);
      })()
    : h('button', { type: 'button', class: 'todo-titulo' + (t.isCompleted ? ' hecho' : ''), title: 'Tocar para editar', onclick: () => { tdEditando = t.id; renderTodo(true); } },
        t.title, seg ? h('div', { class: 'todo-meta' }, `⏱ ${fmtDur(seg)} acumulados`) : null);
  return h('div', { class: 'todo-item' },
    h('button', { type: 'button', class: 'check' + (t.isCompleted ? ' hecho' : ''), role: 'checkbox', 'aria-checked': String(t.isCompleted),
      'aria-label': t.isCompleted ? 'Reabrir' : 'Completar', onclick: () => mut('POST', `/api/todos/${t.id}/alternar`) },
      h('span', null, t.isCompleted ? '✓' : '')),
    titulo,
    !t.isCompleted ? h('button', { type: 'button', class: 'btn chico', 'aria-label': 'Plantar en esto', title: 'Plantar en esto', onclick: () => plantarEn(t) }, '🌱') : null,
    h('button', { type: 'button', class: 'btn chico fantasma', 'aria-label': 'Borrar To-Do', title: 'Borrar', onclick: () => mut('DELETE', `/api/todos/${t.id}`) }, '🗑'));
}

function plantarEn(t) {
  if (S.estado && S.estado.fase !== 'idle') { aviso('Ya hay una sesión en curso.', true); }
  if (S.form) { S.form.tareaId = t.projectId; S.form.todoId = t.id; }
  irA('plantar');
  renderPlantarForm();
}

/* ============================== Periodos ============================== */

function rangoDe(tipo, ancla) {
  const a = new Date(ancla);
  let ini, fin;
  if (tipo === 'day') { ini = new Date(a.getFullYear(), a.getMonth(), a.getDate()); fin = new Date(ini.getFullYear(), ini.getMonth(), ini.getDate() + 1); }
  else if (tipo === 'week') {
    const d = (a.getDay() + 6) % 7;
    ini = new Date(a.getFullYear(), a.getMonth(), a.getDate() - d); fin = new Date(ini.getFullYear(), ini.getMonth(), ini.getDate() + 7);
  } else if (tipo === 'month') { ini = new Date(a.getFullYear(), a.getMonth(), 1); fin = new Date(a.getFullYear(), a.getMonth() + 1, 1); }
  else { ini = new Date(a.getFullYear(), 0, 1); fin = new Date(a.getFullYear() + 1, 0, 1); }
  return { ini, fin };
}
function mueveAncla(tipo, ancla, dir) {
  const a = new Date(ancla);
  if (tipo === 'day') return new Date(a.getFullYear(), a.getMonth(), a.getDate() + dir);
  if (tipo === 'week') return new Date(a.getFullYear(), a.getMonth(), a.getDate() + 7 * dir);
  if (tipo === 'month') return new Date(a.getFullYear(), a.getMonth() + dir, 1);
  return new Date(a.getFullYear() + dir, 0, 1);
}
function etiquetaRango(tipo, ancla) {
  const { ini, fin } = rangoDe(tipo, ancla);
  const L = 'es';
  if (tipo === 'day') return ini.toLocaleDateString(L, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
  if (tipo === 'week') {
    const ult = new Date(fin.getTime() - 86400000);
    return `${ini.toLocaleDateString(L, { day: 'numeric', month: 'short' })} – ${ult.toLocaleDateString(L, { day: 'numeric', month: 'short', year: 'numeric' })}`;
  }
  if (tipo === 'month') return ini.toLocaleDateString(L, { month: 'long', year: 'numeric' });
  return String(ini.getFullYear());
}
const RANGOS = [['day', 'Día'], ['week', 'Semana'], ['month', 'Mes'], ['year', 'Año']];

/* Controles de periodo reutilizables; `estado` es {rango, ancla}. */
function controlPeriodo(estado, alCambiar) {
  const seg = h('div', { class: 'segmentado', role: 'group', 'aria-label': 'Periodo' }, RANGOS.map(([k, t]) =>
    h('button', { type: 'button', 'data-r': k, class: estado.rango === k ? 'on' : '', onclick: () => { estado.rango = k; alCambiar(); } }, t)));
  const { fin } = rangoDe(estado.rango, estado.ancla);
  const esActual = fin.getTime() > Date.now();
  return h('div', { class: 'bosque-cab' }, seg,
    h('div', { class: 'periodo' },
      h('button', { type: 'button', class: 'btn chico', 'aria-label': 'Periodo anterior', onclick: () => { estado.ancla = mueveAncla(estado.rango, estado.ancla, -1); alCambiar(); } }, '◀'),
      h('span', { class: 'etq' }, etiquetaRango(estado.rango, estado.ancla)),
      h('button', { type: 'button', class: 'btn chico', 'aria-label': 'Periodo siguiente', disabled: esActual, onclick: () => { estado.ancla = mueveAncla(estado.rango, estado.ancla, 1); alCambiar(); } }, '▶'),
      h('button', { type: 'button', class: 'btn chico', onclick: () => { estado.ancla = new Date(); alCambiar(); } }, 'Hoy')));
}

/* ============================== Bosque ============================== */

function djb2(str) {
  const M = (1n << 64n) - 1n;
  let hsh = 5381n;
  for (const b of new TextEncoder().encode(str)) hsh = (((hsh << 5n) + hsh) + BigInt(b)) & M;
  return hsh;
}

/* Réplica de IsometricGridLayout.layout de la versión macOS. */
function disposicion(sesiones, minimo) {
  const n = sesiones.length;
  let N = Math.max(minimo || 5, 5);
  while (N * N < Math.max(n, 1)) N++;
  if (n > Math.floor(N * N * 0.72)) N++;
  const total = N * N, usadas = new Set(), colocados = [];
  const orden = sesiones.slice().sort((a, b) => Date.parse(a.startTime) - Date.parse(b.startTime));
  for (const s of orden) {
    const ini = Number(djb2(s.id) % BigInt(total));
    let idx = ini, intento = 0;
    const paso = Math.max(1, Math.floor(total / 2) | 1);
    while (usadas.has(idx) && intento < total) { intento++; idx = (ini + intento * paso) % total; }
    if (usadas.has(idx)) { for (let i = 0; i < total; i++) if (!usadas.has(i)) { idx = i; break; } }
    usadas.add(idx);
    colocados.push({ fila: Math.floor(idx / N), col: idx % N, s });
  }
  colocados.sort((a, b) => ((a.fila + a.col) - (b.fila + b.col)) || (a.fila - b.fila));
  return { N, colocados };
}

const BQ = {};
let bqListo = false;

function construyeBosque() {
  const v = $('#vista-bosque');
  BQ.ctl = h('div');
  BQ.proy = h('select', { 'aria-label': 'Proyecto', onchange: () => { S.bosque.proyecto = BQ.proy.value; S.bosque.sel = null; renderBosque(); } });
  BQ.resumen = h('div', { class: 'resumen' });
  BQ.parcela = h('div', { class: 'parcela' });
  BQ.detalle = h('div', { class: 'tarjeta', 'aria-live': 'polite' });
  v.appendChild(h('div', { class: 'fila sep', style: { marginBottom: '.5rem' } }, h('h2', { style: { margin: 0 } }, 'Tu bosque'), BQ.proy));
  v.appendChild(BQ.ctl); v.appendChild(BQ.resumen);
  v.appendChild(h('div', { class: 'bosque-cuerpo' }, BQ.parcela, BQ.detalle));
  bqListo = true;
}

function renderBosque() {
  if (!bqListo || !S.datos) return;
  const B = S.bosque;
  opcionesSelect(BQ.proy, [['', 'Todos los proyectos'], ...tareas().map(t => [t.id, `${emojiIcono(t.iconName)} ${t.name}${t.isArchived ? ' (archivado)' : ''}`])], B.proyecto);
  vacia(BQ.ctl); BQ.ctl.appendChild(controlPeriodo(B, renderBosque));
  const { ini, fin } = rangoDe(B.rango, B.ancla);
  const ses = S.datos.sessions.filter(s => {
    const t = Date.parse(s.startTime);
    return t >= ini.getTime() && t < fin.getTime() && (!B.proyecto || s.taskId === B.proyecto);
  });
  const plantados = ses.filter(s => s.status !== 'withered');
  const seg = plantados.reduce((a, s) => a + (s.actualDurationSeconds || 0), 0);
  vacia(BQ.resumen);
  BQ.resumen.append(h('span', null, '🌳 ', h('b', null, plantados.length), ' plantados'),
    h('span', null, '🥀 ', h('b', null, ses.length - plantados.length), ' marchitos'),
    h('span', null, '⏱ ', h('b', null, fmtDur(seg)), ' de foco'));
  if (B.sel && !ses.find(s => s.id === B.sel)) B.sel = null;

  const { N, colocados } = disposicion(ses, 5);
  const tw = 100, th = 50, k = 0.62, alto = 70;
  const mapaTareas = new Map(tareas().map(t => [t.id, t]));
  let tiles = '', arboles = '';
  for (let r = 0; r < N; r++) for (let c = 0; c < N; c++) {
    const x = (c - r) * tw / 2, y = (c + r) * th / 2;
    tiles += `<polygon points="${x},${y} ${x + tw / 2},${y + th / 2} ${x},${y + th} ${x - tw / 2},${y + th / 2}" class="${(r + c) % 2 ? 'tile-a' : 'tile-b'}"/>`;
  }
  // bordes de tierra
  const izq = `${-N * tw / 2},${N * th / 2} 0,${N * th} 0,${N * th + 14} ${-N * tw / 2},${N * th / 2 + 14}`;
  const der = `${N * tw / 2},${N * th / 2} 0,${N * th} 0,${N * th + 14} ${N * tw / 2},${N * th / 2 + 14}`;
  const tierra = `<polygon points="${izq}" class="tierra-i"/><polygon points="${der}" class="tierra-d"/>`;
  for (const { fila, col, s } of colocados) {
    const cx = (col - fila) * tw / 2, cy = (col + fila) * th / 2 + th / 2;
    const t = mapaTareas.get(s.taskId);
    const etapa = s.status === 'withered' ? 'withered' : 'matureTree';
    const sel = B.sel === s.id;
    arboles += `<g class="arbol-bosque" tabindex="0" role="button" data-id="${s.id}" aria-label="${(ESPECIES[s.species] || 'Árbol')}, ${s.status === 'withered' ? 'marchito' : 'plantado'}">` +
      `<ellipse class="aro" cx="${cx}" cy="${cy + 2}" rx="${tw * .3}" ry="${th * .3}" fill="none" stroke="${colorSeguro(t && t.colorHex)}" stroke-width="${sel ? 4 : 2}" opacity="${sel ? 1 : .8}"/>` +
      `<g transform="translate(${cx} ${cy + 4}) scale(${k}) translate(-50 -108)">${arbolInterior(s.species, etapa)}</g>` +
      `<circle cx="${cx}" cy="${cy - 20}" r="${tw * .26}" fill="transparent"/></g>`;
  }
  const minX = -N * tw / 2 - 6, w = N * tw + 12, minY = -alto, hh = N * th + alto + 22;
  BQ.parcela.innerHTML = `<svg viewBox="${minX} ${minY} ${w} ${hh}" role="group" aria-label="Parcela del bosque">${tierra}${tiles}${arboles}</svg>`;
  BQ.parcela.querySelectorAll('.arbol-bosque').forEach(g => {
    const pick = () => { B.sel = g.dataset.id; renderBosque(); const n = BQ.parcela.querySelector(`[data-id="${B.sel}"]`); if (n) n.focus({ preventScroll: true }); };
    g.addEventListener('click', pick);
    g.addEventListener('keydown', ev => { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); pick(); } });
  });
  renderDetalleArbol(ses);
}

function renderDetalleArbol(ses) {
  vacia(BQ.detalle);
  const s = ses.find(x => x.id === S.bosque.sel);
  if (!s) {
    BQ.detalle.appendChild(h('div', { class: 'vacio' }, ses.length ? 'Toca un árbol para ver su detalle.' : 'No hay sesiones en este periodo. ¡Planta tu primer árbol!'));
    return;
  }
  const t = tareaPor(s.taskId), marchito = s.status === 'withered';
  const ico = h('div'); ico.innerHTML = arbolSVG(s.species, marchito ? 'withered' : 'matureTree');
  const fecha = new Date(s.startTime);
  BQ.detalle.appendChild(h('div', { class: 'detalle-arbol' }, ico.firstChild,
    h('div', { class: 'crece' },
      h('h3', null, `${ESPECIES[s.species] || 'Árbol'} ${marchito ? '(marchito)' : ''}`),
      h('div', null, h('span', { class: 'punto', style: { background: colorSeguro(t && t.colorHex) } }), t ? `${emojiIcono(t.iconName)} ${t.name}` : 'Proyecto eliminado'),
      s.todoTitleSnapshot ? h('div', null, '✅ ', s.todoTitleSnapshot) : null,
      h('div', null, '⏱ ', fmtDur(s.actualDurationSeconds), s.plannedDurationSeconds ? ` de ${fmtDur(s.plannedDurationSeconds)} planeados` : ''),
      h('div', null, '🕒 ', fecha.toLocaleString('es', { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })),
      s.note ? h('p', { style: { marginTop: '.4rem' } }, '📝 ', s.note) : h('p', { class: 'muted peq' }, 'Sin nota.'))));
}

/* ============================== Proyectos ============================== */

const PY = {};
let pyListo = false;

function construyeProyectos() {
  const v = $('#vista-proyectos');
  PY.lista = h('div', { class: 'tarjeta lista-proy' });
  PY.dist = h('div', { class: 'tarjeta dist' });
  PY.arch = h('button', { type: 'button', class: 'btn', onclick: verArchivados });
  v.appendChild(h('div', { class: 'fila sep', style: { marginBottom: '.8rem' } },
    h('h2', { style: { margin: 0 } }, 'Proyectos'),
    h('div', { class: 'fila' }, PY.arch,
      h('button', { type: 'button', class: 'btn pri', onclick: () => formProyecto(null) }, '＋ Nuevo proyecto'))));
  v.appendChild(PY.lista); v.appendChild(PY.dist);
  pyListo = true;
}

function minutosEn(taskId, ini, fin) {
  let seg = 0;
  for (const s of S.datos.sessions) {
    if (s.status !== 'completed' || s.taskId !== taskId) continue;
    const t = Date.parse(s.startTime);
    if (t >= ini.getTime() && t < fin.getTime()) seg += s.actualDurationSeconds || 0;
  }
  return seg / 60;
}

function barraMeta(etq, min, meta, color) {
  const pct = meta > 0 ? Math.min(100, (min / meta) * 100) : 0;
  return h('div', null,
    h('div', { class: 'fila sep meta' }, h('span', null, etq), h('span', null, meta > 0 ? `${Math.round(min)} / ${meta} min` : `${Math.round(min)} min (sin meta)`)),
    h('div', { class: 'barra', role: 'progressbar', 'aria-valuemin': '0', 'aria-valuemax': '100', 'aria-valuenow': String(Math.round(pct)), 'aria-label': etq },
      h('i', { style: { width: pct.toFixed(1) + '%', background: pct >= 100 ? 'var(--ok)' : color } })));
}

function renderProyectos() {
  if (!pyListo || !S.datos) return;
  const hoy = rangoDe('day', new Date()), sem = rangoDe('week', new Date());
  vacia(PY.lista);
  const act = activas();
  if (!act.length) PY.lista.appendChild(h('div', { class: 'vacio' }, 'No hay proyectos activos. Crea uno para empezar.'));
  for (const t of act) {
    const col = colorSeguro(t.colorHex);
    PY.lista.appendChild(h('div', { class: 'proyecto' },
      h('div', { class: 'proy-ico', style: { background: col + '33', border: `2px solid ${col}` }, 'aria-hidden': 'true' }, emojiIcono(t.iconName)),
      h('h3', { class: 'proy-nom', title: t.name }, t.name),
      h('div', { class: 'proy-metas' },
        barraMeta('Hoy', minutosEn(t.id, hoy.ini, hoy.fin), t.dailyGoalMinutes, col),
        barraMeta('Semana', minutosEn(t.id, sem.ini, sem.fin), t.weeklyGoalMinutes, col)),
      h('div', { class: 'proy-acc' },
        h('button', { type: 'button', class: 'btn chico fantasma', title: 'Editar', 'aria-label': `Editar ${t.name}`, onclick: () => formProyecto(t) }, '✏️'),
        h('button', { type: 'button', class: 'btn chico fantasma', title: 'Archivar', 'aria-label': `Archivar ${t.name}`, onclick: () => archivaProyecto(t, true) }, '📦'))));
  }
  // Distribución del periodo
  vacia(PY.dist);
  const { ini, fin } = rangoDe(S.proy.rango, S.proy.ancla);
  const filas = tareas().map(t => ({ t, min: minutosEn(t.id, ini, fin) })).filter(x => x.min > 0).sort((a, b) => b.min - a.min);
  const total = filas.reduce((a, x) => a + x.min, 0);
  PY.dist.appendChild(h('h3', null, 'Distribución del tiempo'));
  PY.dist.appendChild(controlPeriodo(S.proy, renderProyectos));
  if (!filas.length) PY.dist.appendChild(h('div', { class: 'vacio' }, 'Sin tiempo registrado en este periodo.'));
  else {
    const max = filas[0].min;
    for (const { t, min } of filas)
      PY.dist.appendChild(h('div', { class: 'dist-fila', style: { '--c': colorSeguro(t.colorHex) } },
        h('span', { class: 'nom' }, `${emojiIcono(t.iconName)} ${t.name}`),
        h('div', { class: 'barra', role: 'img', 'aria-label': `${t.name}: ${fmtMin(min)}` }, h('i', { style: { width: (min / max * 100).toFixed(1) + '%' } })),
        h('span', { class: 'val' }, fmtMin(min))));
    PY.dist.appendChild(h('p', { class: 'muted peq' }, `Total: ${fmtMin(total)}`));
  }
  const nArch = tareas().filter(t => t.isArchived).length;
  PY.arch.hidden = !nArch;
  PY.arch.textContent = `📦 Archivados (${nArch})`;
}

function verArchivados() {
  const lista = h('div', null, tareas().filter(t => t.isArchived).map(t => h('div', { class: 'todo-item' },
    h('span', { 'aria-hidden': 'true' }, emojiIcono(t.iconName)), h('span', { class: 'crece' }, t.name),
    h('button', { type: 'button', class: 'btn chico', onclick: () => { m.cerrar(); archivaProyecto(t, false); } }, 'Restaurar'),
    h('button', { type: 'button', class: 'btn chico peligro', onclick: () => { m.cerrar(); borraProyecto(t); } }, 'Borrar'))));
  const m = abrirModal('Proyectos archivados', lista, [h('button', { type: 'button', class: 'btn', onclick: () => m.cerrar() }, 'Cerrar')]);
}

function cuerpoTarea(t, extra) {
  return Object.assign({ name: t.name, colorHex: t.colorHex, iconName: t.iconName, dailyGoalMinutes: t.dailyGoalMinutes, weeklyGoalMinutes: t.weeklyGoalMinutes, isArchived: !!t.isArchived }, extra || {});
}
async function archivaProyecto(t, archivar) { await mut('PUT', `/api/tareas/${t.id}`, cuerpoTarea(t, { isArchived: archivar })); }
async function borraProyecto(t) {
  const ok = await confirmar({ titulo: 'Borrar proyecto', texto: `Se borrará «${t.name}» y sus To-Do pasarán a otro proyecto. No se puede borrar el último proyecto.`, ok: 'Borrar', peligro: true });
  if (ok) await mut('DELETE', `/api/tareas/${t.id}`);
}

function formProyecto(t) {
  const d = t ? Object.assign({}, t) : { name: '', colorHex: COLORES[0], iconName: 'leaf.fill', dailyGoalMinutes: 60, weeklyGoalMinutes: 300, isArchived: false };
  const nombre = h('input', { type: 'text', value: d.name, maxlength: '60', 'aria-label': 'Nombre' });
  const diaria = h('input', { type: 'number', min: '0', max: '1440', value: d.dailyGoalMinutes, inputmode: 'numeric' });
  const semanal = h('input', { type: 'number', min: '0', max: '10080', value: d.weeklyGoalMinutes, inputmode: 'numeric' });
  const sw = h('div', { class: 'swatches' });
  const ic = h('div', { class: 'iconos' });
  const pintaSel = () => {
    vacia(sw); vacia(ic);
    const lista = COLORES.includes(d.colorHex) ? COLORES : [d.colorHex, ...COLORES];
    for (const c of lista) sw.appendChild(h('button', { type: 'button', class: 'swatch' + (c === d.colorHex ? ' on' : ''), style: { background: colorSeguro(c) }, 'aria-label': 'Color ' + c, onclick: () => { d.colorHex = c; pintaSel(); } }));
    for (const [k, e] of Object.entries(ICONOS)) ic.appendChild(h('button', { type: 'button', class: 'icono-btn' + (k === d.iconName ? ' on' : ''), 'aria-label': 'Ícono ' + e, onclick: () => { d.iconName = k; pintaSel(); } }, e));
  };
  pintaSel();
  const cuerpo = h('div', null,
    h('label', { class: 'campo' }, h('span', null, 'Nombre'), nombre),
    h('div', { class: 'campo' }, h('span', null, 'Color')), sw,
    h('div', { class: 'campo', style: { marginTop: '.6rem' } }, h('span', null, 'Ícono')), ic,
    h('div', { class: 'grid2', style: { marginTop: '.6rem' } },
      h('label', { class: 'campo' }, h('span', null, 'Meta diaria (min)'), diaria),
      h('label', { class: 'campo' }, h('span', null, 'Meta semanal (min)'), semanal)));
  const m = abrirModal(t ? 'Editar proyecto' : 'Nuevo proyecto', cuerpo, [
    h('button', { type: 'button', class: 'btn', onclick: () => m.cerrar() }, 'Cancelar'),
    h('button', {
      type: 'button', class: 'btn pri', onclick: async () => {
        const n = nombre.value.trim();
        if (!n) { aviso('Ponle un nombre al proyecto.', true); nombre.focus(); return; }
        d.name = n;
        d.dailyGoalMinutes = Math.max(0, parseInt(diaria.value, 10) || 0);
        d.weeklyGoalMinutes = Math.max(0, parseInt(semanal.value, 10) || 0);
        m.cerrar();
        if (t) await mut('PUT', `/api/tareas/${t.id}`, cuerpoTarea(d));
        else await mut('POST', '/api/tareas', { name: d.name, colorHex: d.colorHex, iconName: d.iconName, dailyGoalMinutes: d.dailyGoalMinutes, weeklyGoalMinutes: d.weeklyGoalMinutes });
      }
    }, 'Guardar')]);
}

/* ============================== Bloqueo ============================== */

const BL = {};
let blListo = false;

function construyeBloqueo() {
  const v = $('#vista-bloqueo');
  BL.estado = h('div', { class: 'tarjeta' });
  BL.pases = h('div', { class: 'tarjeta' });
  BL.paseLista = h('div');
  BL.paseCat = h('select', { 'aria-label': 'Categoría del pase' });
  BL.paseMotivo = h('textarea', { placeholder: 'Explica por qué lo necesitas ahora…', 'aria-label': 'Motivo del pase', oninput: actualizaFormPase });
  BL.paseCont = h('div', { class: 'meta' });
  BL.paseBtn = h('button', { type: 'button', class: 'btn pri', onclick: pidePase }, 'Pedir pase de emergencia');
  BL.paseForm = h('div', null,
    h('label', { class: 'campo' }, h('span', null, 'Categoría (sólo las que tienen fricción)'), BL.paseCat),
    h('label', { class: 'campo' }, h('span', null, 'Motivo'), BL.paseMotivo), BL.paseCont,
    h('div', { style: { marginTop: '.5rem' } }, BL.paseBtn));
  BL.paseInfo = h('div');
  BL.pases.append(h('h2', null, 'Pase de emergencia'), BL.paseInfo, BL.paseLista, BL.paseForm);
  BL.reglas = h('div', { class: 'tarjeta' });
  BL.conexion = h('div', { class: 'tarjeta' });
  v.append(h('h2', null, 'Bloqueo'), BL.estado, BL.pases, BL.reglas, BL.conexion);
  blListo = true;
}

const bloq = () => (S.estado ? S.estado.bloqueo : null);

function renderBloqueoTodo() {
  if (!blListo) return;
  renderBloqueoTick();
  cargaReglas();
  renderConexion();
}

function renderBloqueoTick() {
  if (!blListo || !S.estado) return;
  const b = bloq();
  // Estado
  vacia(BL.estado);
  BL.estado.append(
    h('div', { class: 'fila sep' }, h('h3', { style: { margin: 0 } }, 'Estado'),
      h('span', { class: 'etiqueta ' + (b.activo ? 'ok' : 'permitido') }, b.activo ? '🔒 Activo' : 'Inactivo')),
    h('p', { class: 'muted', style: { marginTop: '.4rem' } }, b.activo ? 'Activo mientras dure la sesión de foco.' : 'Se activa al plantar y se apaga al terminar (los descansos no bloquean).'),
    h('div', { class: 'kv' },
      h('span', null, 'Archivo hosts'), estadoOk(b.hosts),
      h('span', null, 'Servidor DNS (celular)'), estadoOk(b.dns)),
    h('div', { class: 'contadores' },
      h('div', { class: 'contador' }, h('b', null, b.procesosCerrados), 'procesos cerrados'),
      h('div', { class: 'contador' }, h('b', null, `${b.dns.bloqueadas} / ${b.dns.consultas}`), 'consultas DNS bloqueadas / totales')));
  renderPases(b);
  // Reglas: si cambió el bloqueo, relee
  if (S.sucio.bloqueo && !S.reglas) cargaReglas();
  else if (S.reglasLocked !== !!b.activo) renderReglas();
  S.sucio.bloqueo = false;
}

function estadoOk(o) {
  if (!o) return h('span', { class: 'etiqueta permitido' }, '—');
  return o.ok ? h('span', { class: 'etiqueta ok' }, 'Correcto') : h('span', { class: 'etiqueta mal' }, 'Error: ' + (o.error || 'desconocido'));
}

/* --- Pases --- */
let pasesSig = '';
function renderPases(b) {
  const cats = b.categorias.filter(c => c.nivel === 'friccion');
  const pases = b.pases.filter(p => p.estado !== 'vencido');
  BL.paseForm.hidden = !b.activo || !cats.length;
  BL.paseInfo.replaceChildren(
    h('p', { class: 'muted' }, `Pases restantes en esta sesión: `, h('b', null, b.pasesRestantes),
      `. Espera de ${b.esperaSeg} s y ${b.duracionPaseMin} min de duración.`),
    !b.activo ? h('div', { class: 'nota info' }, 'Los pases sólo existen durante una sesión de foco.') : null,
    b.activo && !cats.length ? h('div', { class: 'nota info' }, 'Ninguna categoría tiene nivel «con fricción».') : null,
    h('div', { class: 'nota' }, 'Las categorías «bloqueado» no admiten pase: la única salida es rendirse y marchitar el árbol.'));
  opcionesSelect(BL.paseCat, cats.map(c => [c.id, c.nombre]), BL.paseCat.value);
  actualizaFormPase();
  const sig = pases.map(p => p.id + p.estado).join(',') + '|' + b.pasesRestantes;
  if (sig !== pasesSig) {
    pasesSig = sig;
    vacia(BL.paseLista);
    for (const p of pases) {
      const cat = b.categorias.find(c => c.id === p.categoriaId);
      const nom = cat ? cat.nombre : p.categoriaId;
      let cuerpo;
      if (p.estado === 'esperando') cuerpo = h('div', null, 'Disponible en ', h('span', { class: 'cuenta', 'data-hasta': p.disponibleEn }, '…'));
      else if (p.estado === 'listo') cuerpo = h('div', null, h('p', null, '¿Todavía lo necesitas?'),
        h('button', { type: 'button', class: 'btn pri', onclick: () => mut('POST', `/api/bloqueo/pases/${p.id}/confirmar`) }, 'Sí, confirmar pase'));
      else cuerpo = h('div', null, 'Activo, quedan ', h('span', { class: 'cuenta', 'data-hasta': p.venceEn }, '…'));
      BL.paseLista.appendChild(h('div', { class: 'pase' }, h('div', { class: 'fila sep' }, h('b', null, nom),
        h('span', { class: 'etiqueta ' + (p.estado === 'activo' ? 'ok' : 'friccion') }, { esperando: 'Esperando', listo: 'Listo', activo: 'Activo' }[p.estado] || p.estado)),
        h('p', { class: 'muted peq' }, '“' + p.motivo + '”'), cuerpo));
    }
  }
  BL.paseLista.querySelectorAll('[data-hasta]').forEach(el => {
    const s = Math.max(0, Math.ceil((Date.parse(el.dataset.hasta) - ahoraServidor()) / 1000));
    const t = fmtReloj(s);
    if (el.textContent !== t) el.textContent = t;
  });
}
function actualizaFormPase() {
  const b = bloq(); if (!b) return;
  const n = BL.paseMotivo.value.trim().length, min = b.motivoMinimo;
  BL.paseCont.textContent = `${n} / ${min} caracteres mínimo`;
  BL.paseBtn.disabled = n < min || b.pasesRestantes < 1 || !BL.paseCat.value;
}
async function pidePase() {
  const r = await mut('POST', '/api/bloqueo/pases', { categoriaId: BL.paseCat.value, motivo: BL.paseMotivo.value.trim() });
  if (r) { BL.paseMotivo.value = ''; aviso('Pase solicitado. Espera la cuenta regresiva.'); pasesSig = ''; renderBloqueoTick(); }
}

/* --- Reglas --- */
const clona = o => JSON.parse(JSON.stringify(o));

async function cargaReglas() {
  if (S.reglasDirty && S.reglasDraft) { renderReglas(); return; }
  try {
    S.reglas = await api('GET', '/api/bloqueo/reglas');
    S.reglasDraft = clona(S.reglas);
    renderReglas();
  } catch (e) { /* aviso ya mostrado */ }
}

function renderReglas() {
  if (!blListo) return;
  const b = bloq(), locked = !!(b && b.activo);
  S.reglasLocked = locked;
  const R = S.reglasDraft;
  vacia(BL.reglas);
  BL.reglas.appendChild(h('h2', null, 'Categorías y reglas'));
  if (!R) { BL.reglas.appendChild(h('div', { class: 'vacio' }, 'Cargando reglas…')); return; }
  const cats = locked ? b.categorias : R.categorias;
  if (locked) BL.reglas.appendChild(h('div', { class: 'nota' }, '🔒 Las reglas no se aflojan a mitad de sesión.'));
  const marcar = () => { S.reglasDirty = true; };
  const conFoco = (clave, fn) => { fn(); renderReglas(); const el = BL.reglas.querySelector(`[data-foco="${clave}"]`); if (el) el.focus(); };
  cats.forEach((c, i) => {
    const caja = h('div', { class: 'categoria' });
    const cab = h('div', { class: 'fila sep' });
    if (locked) cab.append(h('b', null, c.nombre), h('span', { class: 'etiqueta ' + c.nivel }, NIVELES[c.nivel] || c.nivel));
    else {
      const nom = h('input', { type: 'text', value: c.nombre, maxlength: '40', 'aria-label': 'Nombre de la categoría', class: 'crece', oninput: () => { c.nombre = nom.value; marcar(); actualizaGuardar(); } });
      const niv = h('select', { 'aria-label': 'Nivel', style: { width: 'auto' }, onchange: () => { c.nivel = niv.value; marcar(); renderReglas(); } },
        Object.entries(NIVELES).map(([k, t]) => h('option', { value: k, selected: c.nivel === k }, t)));
      cab.append(nom, niv, h('button', { type: 'button', class: 'btn chico fantasma', 'aria-label': 'Quitar categoría', title: 'Quitar categoría', onclick: () => { R.categorias.splice(i, 1); marcar(); renderReglas(); } }, '🗑'));
    }
    caja.appendChild(cab);
    if (c.nivel === 'bloqueado') caja.appendChild(h('div', { class: 'nota error' }, 'Sin pase: la única salida es rendirse y marchitar el árbol.'));
    else if (c.nivel === 'friccion') caja.appendChild(h('div', { class: 'nota' }, 'Se puede abrir con un pase de emergencia (motivo escrito, espera y confirmación).'));
    for (const [campo, titulo, ph] of [['dominios', 'Sitios (dominios)', 'ejemplo.com'], ['procesos', 'Apps (procesos)', 'programa.exe']]) {
      const lista = c[campo] || (c[campo] = []);
      caja.appendChild(h('div', { class: 'peq muted', style: { marginTop: '.5rem' } }, titulo));
      caja.appendChild(h('div', { class: 'tags' }, lista.length ? lista.map((x, j) =>
        h('span', { class: 'tag' + (locked ? ' solo' : '') }, x, locked ? null :
          h('button', { type: 'button', 'aria-label': 'Quitar ' + x, onclick: () => { lista.splice(j, 1); marcar(); renderReglas(); } }, '×'))) : h('span', { class: 'muted peq' }, 'Ninguno')));
      if (!locked) {
        const clave = `${i}-${campo}`;
        const inp = h('input', { type: 'text', placeholder: ph, 'data-foco': clave, 'aria-label': 'Agregar ' + titulo, autocapitalize: 'none', autocomplete: 'off', spellcheck: 'false' });
        const agrega = () => {
          let v = inp.value.trim();
          if (campo === 'dominios') v = v.toLowerCase().replace(/^[a-z]+:\/\//, '').replace(/^www\./, '').replace(/[\/?#].*$/, '');
          if (!v) return;
          if (!lista.includes(v)) { lista.push(v); marcar(); }
          conFoco(clave, () => {});
        };
        inp.addEventListener('keydown', ev => { if (ev.key === 'Enter') { ev.preventDefault(); agrega(); } });
        caja.appendChild(h('div', { class: 'add-fila' }, inp, h('button', { type: 'button', class: 'btn chico', onclick: agrega }, 'Agregar')));
      }
    }
    BL.reglas.appendChild(caja);
  });
  if (!cats.length) BL.reglas.appendChild(h('div', { class: 'vacio' }, 'No hay categorías.'));
  if (locked) return;

  // Nueva categoría
  const nueva = h('input', { type: 'text', placeholder: 'Nueva categoría (p. ej. Videojuegos)', maxlength: '40', 'aria-label': 'Nombre de la nueva categoría' });
  const crea = () => {
    const n = nueva.value.trim(); if (!n) return;
    let id = slug(n) || 'categoria', base = id, k = 2;
    while (R.categorias.some(c => c.id === id)) id = base + '-' + (k++);
    R.categorias.push({ id, nombre: n, nivel: 'friccion', dominios: [], procesos: [] });
    marcar(); renderReglas();
  };
  nueva.addEventListener('keydown', ev => { if (ev.key === 'Enter') { ev.preventDefault(); crea(); } });
  BL.reglas.appendChild(h('div', { class: 'add-fila' }, nueva, h('button', { type: 'button', class: 'btn', onclick: crea }, '＋ Crear categoría')));

  // Ajustes de pases
  const num = (clave, etq, min, max) => {
    const inp = h('input', { type: 'number', min, max, inputmode: 'numeric', value: R[clave], oninput: () => { const n = parseInt(inp.value, 10); if (!isNaN(n)) { R[clave] = n; marcar(); actualizaGuardar(); } } });
    return h('label', { class: 'campo' }, h('span', null, etq), inp);
  };
  const chk = h('input', { type: 'checkbox', checked: !!R.bloquearEnDescansoPomodoro, onchange: () => { R.bloquearEnDescansoPomodoro = chk.checked; marcar(); actualizaGuardar(); } });
  BL.reglas.appendChild(h('h3', { style: { marginTop: '1rem' } }, 'Pases de emergencia'));
  BL.reglas.appendChild(h('div', { class: 'grid2' },
    num('esperaSeg', 'Espera antes de poder confirmar (s)', 0, 3600),
    num('duracionPaseMin', 'Duración del pase (min)', 1, 120),
    num('pasesPorSesion', 'Pases por sesión', 0, 20),
    num('motivoMinimo', 'Mínimo de caracteres del motivo', 0, 500)));
  BL.reglas.appendChild(h('label', { class: 'fila', style: { minHeight: '44px' } }, chk, h('span', null, 'Mantener el bloqueo en los descansos del Pomodoro')));

  BL.btnGuardar = h('button', { type: 'button', class: 'btn pri', onclick: guardaReglas }, 'Guardar reglas');
  BL.btnDescartar = h('button', { type: 'button', class: 'btn', onclick: () => { S.reglasDirty = false; S.reglasDraft = clona(S.reglas); renderReglas(); } }, 'Descartar cambios');
  BL.reglas.appendChild(h('div', { class: 'fila', style: { marginTop: '.8rem' } }, BL.btnGuardar, BL.btnDescartar));
  actualizaGuardar();
}
function actualizaGuardar() {
  if (BL.btnGuardar) { BL.btnGuardar.disabled = !S.reglasDirty; BL.btnDescartar.disabled = !S.reglasDirty; }
}
async function guardaReglas() {
  const R = S.reglasDraft;
  try {
    const r = await api('PUT', '/api/bloqueo/reglas', R);
    S.reglas = r && Array.isArray(r.categorias) ? r : clona(R);
    S.reglasDraft = clona(S.reglas);
    S.reglasDirty = false;
    aviso('Reglas guardadas');
    renderReglas();
  } catch (e) { if (e.status !== 401) aviso(e.message, true); }
}

/* --- Conectar celular --- */
let conexionCargando = false;
async function renderConexion() {
  if (!blListo || conexionCargando) return;
  conexionCargando = true;
  try { S.conexion = await api('GET', '/api/conexion'); } catch (e) { /* aviso ya mostrado */ }
  conexionCargando = false;
  const c = S.conexion;
  vacia(BL.conexion);
  BL.conexion.appendChild(h('h2', null, '📱 Conectar celular'));
  if (!c) { BL.conexion.appendChild(h('div', { class: 'vacio' }, 'No se pudo leer la conexión.')); return; }
  const ip = (c.ips && c.ips[0]) || 'la IP del PC';
  const ts = c.tailscale;
  const qrDe = (svg, etiqueta) => {
    const q = h('div', { class: 'qr', role: 'img', 'aria-label': etiqueta });
    q.innerHTML = svg || '';
    return q;
  };

  // Opción A: Tailscale, el celular llega al PC (y a su filtro DNS) desde cualquier red.
  BL.conexion.appendChild(h('h3', null, 'A · En cualquier red, con Tailscale (recomendado)'));
  if (ts) {
    BL.conexion.append(
      h('ol', { class: 'pasos' },
        h('li', null, 'En el celular, instala ', h('b', null, 'Tailscale'), ' (Play Store) y entra con la misma cuenta que en el PC.'),
        h('li', null, 'Escanea este QR con la cámara del celular (con Tailscale encendido).'),
        h('li', null, h('b', null, 'Para que el bloqueo alcance al celular'), ': en login.tailscale.com → DNS → Global nameservers → agrega ',
          h('b', null, ts.ip), ' (este PC) y activa ', h('b', null, 'Override local DNS'), '.'),
        h('li', null, 'En este PC: menú de Tailscale → desmarca ', h('b', null, 'Use Tailscale DNS settings'), ' (el PC no debe depender de sí mismo).'),
        h('li', null, 'En el celular: en Ajustes busca «VPN» → engranaje de Tailscale → ', h('b', null, 'VPN siempre activa'),
          '; y en Apps → Tailscale: Inicio automático activado y Ahorro de batería sin restricciones.'),
        h('li', null, 'Ajustes → Conexión y compartir → ', h('b', null, 'DNS privado'), ' → ', h('b', null, 'Desactivado'), '.')),
      qrDe(ts.qrSvg, 'Código QR para conectar el celular por Tailscale'),
      h('div', { class: 'url' }, ts.url),
      h('div', { class: 'nota' }, 'Si apagas el PC, pausa Tailscale en el celular: mientras esté encendido, el celular le pide los nombres al PC y sin él no navega.'));
  } else {
    BL.conexion.append(h('div', { class: 'nota info' },
      'Tailscale no está activo en este PC. Instálalo desde tailscale.com, inicia sesión y corre como administrador C:\\Program Files\\MyForest\\configurar.ps1 (abre el firewall para Tailscale). Los pasos están en el README, sección «Celular en cualquier red».'));
  }

  // Opción B: sólo en la Wi-Fi de la casa, sin instalar nada en el celular.
  BL.conexion.append(
    h('h3', { style: { marginTop: '1rem' } }, 'B · Sólo en la Wi-Fi de la casa'),
    h('ol', { class: 'pasos' },
      h('li', null, h('b', null, 'Escanea el QR'), ' con la cámara del celular, estando en la misma Wi-Fi que el PC.'),
      h('li', null, h('b', null, 'Para que el bloqueo alcance al celular'), ' (Xiaomi con HyperOS): Ajustes → Wi-Fi → toca (i) junto a la red de tu casa → Configuración de IP → ', h('b', null, 'Estática'),
        '. DNS 1 = ', h('b', null, ip), ' (la IP del PC) y DNS 2 = la IP del router.'),
      h('li', null, 'Ajustes → Conexión y compartir → ', h('b', null, 'DNS privado'), ' → ', h('b', null, 'Desactivado'), '.'),
      h('li', null, h('b', null, 'Aviso honesto:'), ' con datos móviles el bloqueo no aplica; sólo funciona mientras el celular esté en tu Wi-Fi.')),
    qrDe(c.qrSvg, 'Código QR para conectar el celular en la Wi-Fi'),
    h('div', { class: 'peq muted' }, 'Dirección:'), h('div', { class: 'url' }, c.urlCelular),
    h('div', { class: 'peq muted', style: { marginTop: '.5rem' } }, 'IPs del PC: ', (c.ips || []).join(', ') || 'ninguna detectada', ` · puerto ${c.puerto}`),
    h('div', { class: 'fila', style: { marginTop: '.5rem' } }, h('span', null, 'Servidor DNS:'), h('span', { class: 'etiqueta ' + (c.dnsActivo ? 'ok' : 'mal') }, c.dnsActivo ? 'Activo' : 'Inactivo')),
    h('div', { style: { marginTop: '.6rem' } }, h('button', { type: 'button', class: 'btn chico', onclick: renderConexion }, 'Actualizar')));
}

/* ============================== Navegación e inicio ============================== */

function irA(tab) {
  S.tab = tab;
  document.querySelectorAll('.pestanas button').forEach(b => {
    const on = b.dataset.tab === tab;
    b.classList.toggle('activa', on);
    if (on) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
  });
  document.querySelectorAll('.vista').forEach(v => { v.hidden = v.dataset.vista !== tab; });
  S.sucio[tab] = true;
  if (tab === 'plantar') { renderPlantarForm(); renderPlantar(); }
  else if (tab === 'bloqueo') { S.reglas = S.reglasDirty ? S.reglas : null; pasesSig = ''; renderBloqueoTodo(); }
  else refrescaVisible();
  window.scrollTo(0, 0);
}

function arranca() {
  construyePlantar(); construyeTodo(); construyeBosque(); construyeProyectos(); construyeBloqueo();
  document.querySelectorAll('.pestanas button').forEach(b => b.addEventListener('click', () => irA(b.dataset.tab)));
  document.addEventListener('visibilitychange', () => { if (!document.hidden) { sondeaEstado(); cargaDatos(); } });
  window.addEventListener('online', () => { sondeaEstado(); cargaDatos(); });
  if (!lsGet(TOKEN_KEY)) { mostrarSinAcceso(); return; }
  $('#app').hidden = false;
  sondeaEstado();
  cargaDatos();
  setInterval(sondeaEstado, 1000);
  setInterval(cargaDatos, 15000);
}

document.addEventListener('DOMContentLoaded', arranca);
