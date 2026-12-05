/* Shared, dependency-free local UI. Native hosts own all audio and permissions. */
(() => {
  'use strict';
  const $ = (selector, root = document) => root.querySelector(selector);
  const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
  const escape = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  const paths = {
    home:'M3 10 12 3l9 7v10a1 1 0 0 1-1 1h-5v-7H9v7H4a1 1 0 0 1-1-1Z',
    sliders:'M4 5h5m4 0h7M4 12h9m4 0h3M4 19h2m4 0h10M9 2v6m4 1v6M6 16v6',
    mic:'M9 5a3 3 0 0 1 6 0v7a3 3 0 0 1-6 0Zm-4 6v1a7 7 0 0 0 14 0v-1M12 19v3m-4 0h8',
    monitor:'M3 4h18v13H3Zm9 13v4m-4 0h8',
    phone:'M7 2h10a1 1 0 0 1 1 1v18a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1V3a1 1 0 0 1 1-1Zm3 17h4',
    headphones:'M3 14v-3a9 9 0 0 1 18 0v3M3 13h3v8H3Zm15 0h3v8h-3Z',
    wifi:'M2 8a16 16 0 0 1 20 0M5 12a11 11 0 0 1 14 0m-11 4a6 6 0 0 1 8 0m-4 4h.01',
    usb:'M12 3v15a3 3 0 1 1-3 3m3-18-3 3m3-3 3 3m-3 9 6-5V7M6 9v3l6 5m5-13h2v3h-2ZM5 6h2v3H5Z',
    direct:'M4 9a11 11 0 0 1 16 0M7 12a7 7 0 0 1 10 0M12 16h.01M2 17l3 3-3 3m3-3h14m3-3-3 3 3 3',
    chart:'M3 3v18h18M6 15l4-5 4 3 6-8',
    settings:'M9 3h6l1 3 3 1 2 5-2 5-3 1-1 3H9l-1-3-3-1-2-5 2-5 3-1Zm3 5a4 4 0 1 0 0 8 4 4 0 0 0 0-8Z',
    layers:'m12 3 10 5-10 5L2 8Zm-10 9 10 5 10-5M2 16l10 5 10-5',
    power:'M12 2v10M6 5a9 9 0 1 0 12 0',
    sun:'M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8ZM12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5',
    moon:'M20 14.5A8 8 0 0 1 9.5 4 9 9 0 1 0 20 14.5Z',
    arrow:'M4 12h16m-5-5 5 5-5 5',
    arrows:'M3 7h18m-4-4 4 4-4 4M21 17H3m4-4-4 4 4 4',
    play:'m8 4 13 8-13 8Z',
    pause:'M7 4v16M17 4v16',
    volume:'M3 9h4l5-5v16l-5-5H3Zm13-1a6 6 0 0 1 0 8m3-11a10 10 0 0 1 0 14',
    clock:'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18Zm0 4v5l4 2',
    shield:'m12 2 9 4v6c0 5-5 8-9 10-4-2-9-5-9-10V6Zm-4 10 3 3 5-6',
    wave:'M2 12h3l3-8 4 16 4-16 3 8h3',
    game:'M7 7h10a4 4 0 0 1 4 4l1 6a2 2 0 0 1-3 2l-4-3H9l-4 3a2 2 0 0 1-3-2l1-6a4 4 0 0 1 4-4Zm0 3v5m-2-2h4m7-2h.01m3 3h.01',
    music:'M9 18V5l11-2v13M9 9l11-2M9 18a3 2 0 1 1-6 0 3 2 0 0 1 6 0Zm11-2a3 2 0 1 1-6 0 3 2 0 0 1 6 0Z',
    refresh:'M20 7a9 9 0 0 0-15-2L2 8m0-6v6h6m-4 9a9 9 0 0 0 15 2l3-3m0 6v-6h-6',
    copy:'M9 8h12v13H9ZM5 16H3V3h12v2',
    download:'M12 3v12m-5-5 5 5 5-5M3 16v5h18v-5',
    upload:'M12 15V3m-5 5 5-5 5 5M3 16v5h18v-5',
    info:'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18Zm0 8v6m0-10h.01',
    check:'m5 12 4 4L20 5',
    keyboard:'M2 5h20v14H2Zm4 4h.01m4 0h.01m4 0h.01m4 0h.01M6 13h.01m4 0h.01m4 0h4M6 16h12',
    link:'m10 13 4-4M8 16l-2 2a4 4 0 0 1-6-6l4-4a4 4 0 0 1 6 0m4 8a4 4 0 0 0 6 0l4-4a4 4 0 0 0-6-6l-2 2',
    record:'M12 4a8 8 0 1 0 0 16 8 8 0 0 0 0-16Zm0 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z'
  };
  const icon = name => `<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="${paths[name] || paths.sliders}"/></svg>`;
  const nav = [
    ['overview','home','Panel principal','Tu centro de audio','TODO EN SU LUGAR','Dos direcciones. Una conexión. Todo bajo tu control.'],
    ['audio','headphones','Dispositivos','Cada sonido, a su lugar','ENTRADAS Y SALIDAS','Elige qué compartes y dónde quieres escucharlo.'],
    ['processing','sliders','Procesamiento','Dale forma a tu sonido','TU SONIDO, A TU MANERA','Ajustes precisos, aplicados a la señal que envías.'],
    ['connection','wifi','Conexión','Conecta tus dispositivos','CERCA, SIN COMPLICACIONES','Red local, Wi-Fi Direct o USB. Tú eliges el camino.'],
    ['profiles','layers','Perfiles','Un ajuste para cada momento','LISTO PARA LO QUE SIGUE','Empieza con un perfil y hazlo tuyo.'],
    ['stats','chart','Estadísticas','Todo a la vista','LO QUE PASA EN TU CONEXIÓN','Sigue los niveles de audio y el tráfico entre tus dispositivos.'],
    ['preferences','settings','Preferencias','Hecho a tu medida','LOS DETALLES TAMBIÉN CUENTAN','Apariencia, comportamiento y tus ajustes guardados.']
  ];
  const profileInfo = {
    balanced:['wave','Equilibrado','Señal sin procesar','Una base neutral para ajustar el sonido a tu gusto.'],
    voice:['mic','Voz','Claridad al hablar','Procesamiento pensado para conversaciones y llamadas.'],
    gaming:['game','Juegos','Respuesta ágil','Un punto de partida para sesiones de juego y chat.'],
    music:['music','Música','Escucha detallada','Un perfil para disfrutar el audio con una respuesta musical.']
  };
  const dspDefaults = {enabled:false,gainDb:0,eq:Array(10).fill(0),highPassHz:0,gateEnabled:false,gateDb:-50,compressorEnabled:false,compressorThresholdDb:-18,compressorRatio:3,limiterEnabled:false,agcEnabled:false,agcTargetDb:-18,balance:0,width:100};
  const nativeWindows = !!window.chrome?.webview;
  const nativeAndroid = !!window.OscumaNative?.postMessage;
  const nativeAvailable = nativeWindows || nativeAndroid;
  let state = {
    platform: nativeAndroid || new URLSearchParams(location.search).get('platform') === 'android' ? 'android' : 'windows',
    version:'0.1.0-alpha.13',status:'Desconectado',running:false,connected:false,localFlags:0,activeFlags:0,
    settings:{theme:'dark',accent:'purple',density:'comfortable',fontScale:100,reduceMotion:false,profile:'balanced',port:49821,connectionMode:'lan',desktopPercent:100,monitorPercent:100,microphonePercent:100,playbackPercent:100,bufferScale:2,loudnessGainMb:0,mic:{...dspDefaults},desktop:{...dspDefaults}},
    devices:{},stats:{},capabilities:{},connection:{},preview:!nativeAvailable
  };
  let nativeSettingsReady = false;
  let builtPlatform = '', currentPage = 'overview', toastTimer, requestSequence = 0, lastChartAt = 0, flagsPending = 0;
  const pending = new Map(), edits = new Map(), samples = [];
  const isAndroid = () => state.platform === 'android';
  const source = () => isAndroid() ? 'mic' : 'desktop';
  const get = (object, path) => path.split('.').reduce((o,k) => o?.[k], object);
  const set = (object,path,value) => {const parts=path.split('.');let at=object;parts.slice(0,-1).forEach(k=>at=at[k] ??= {});at[parts[parts.length-1]]=value;};
  const cap = (name, fallback = false) => {const v=state.capabilities?.[name];return v == null ? fallback : typeof v==='object' ? !!(v.enabled ?? v.available) : !!v;};
  const number = v => typeof v === 'number' && Number.isFinite(v) ? v : null;
  const metric = (v,digits=1) => number(v) == null ? '—' : Number(v).toLocaleString('es-MX',{maximumFractionDigits:digits,minimumFractionDigits:digits});
  const db = v => number(v) == null ? '—' : v <= -96 ? '−∞' : metric(v,1);
  function toast(message,error=false) { const el=$('#toast');el.textContent=message;el.classList.toggle('error',error);el.hidden=false;clearTimeout(toastTimer);toastTimer=setTimeout(()=>el.hidden=true,error?8500:4200); }
  function send(action,payload={}) {
    if (!nativeAvailable) return previewCommand(action,payload);
    const id=String(++requestSequence),request={id,action,payload};
    return new Promise((resolve,reject)=>{
      const modalActions=new Set(['saveSettingsFile','chooseSettingsFile','startRecording','connection.chooseAdb','installMicrophone','exportRecording','scanPairing']);
      const timer=modalActions.has(action)?null:setTimeout(()=>{pending.delete(id);reject(new Error('La aplicación no respondió. Revisa el estado de la conexión.'));},30000);
      pending.set(id,{resolve,reject,timer});
      try {if(nativeWindows)window.chrome.webview.postMessage(request);else window.OscumaNative.postMessage(JSON.stringify(request));}
      catch(error){clearTimeout(timer);pending.delete(id);reject(error);}
    });
  }
  function previewCommand(action,payload) {
    if(action==='updateSettings'){state.settings={...state.settings,...payload.patch};render();return Promise.resolve({});}
    if(action==='applyProfile'){state.settings.profile=payload.name;render();return Promise.resolve({});}
    if(action==='getState'||action==='refreshDevices')return Promise.resolve({});
    if(action==='exportSettings')return Promise.resolve({json:JSON.stringify({application:'OscumaAudioShare',schemaVersion:1,settings:state.settings},null,2)});
    return Promise.reject(new Error('Esta es una vista de diseño. Abre OscumaAudio Share para usar el motor de audio.'));
  }
  window.OscumaHost = Object.freeze({receive(message) {
    try {
      if(typeof message==='string')message=JSON.parse(message);
      if(!message||typeof message!=='object')return;
      if(message.type==='pairing'&&message.data){state.pairingDraft=message.data;renderConnection();showPage('connection');return;}
      if(message.type==='state'&&message.state&&typeof message.state==='object'){
        const next=message.state;if(!['windows','android'].includes(next.platform))return;
        if(next.settings && typeof next.settings==='object')nativeSettingsReady=true;
        state={...state,...next,pairingDraft:next.pairingDraft??null,settings:{...state.settings,...next.settings},preview:!nativeAvailable};render();
      } else if(message.type==='result'){
        const entry=pending.get(String(message.id));if(!entry)return;
        clearTimeout(entry.timer);pending.delete(String(message.id));
        if(message.ok)entry.resolve(message.data ?? message.result ?? {});else entry.reject(new Error(String(message.error || 'No se pudo aplicar el cambio.')));
      }
    } catch {toast('La aplicación devolvió una respuesta que no se pudo leer.',true);}
  }});
  if(nativeWindows)window.chrome.webview.addEventListener('message',event=>window.OscumaHost.receive(event.data));

  const button = (label, command, type='ghost', ico='', extra='') => `<button class="button ${type}" ${command?`data-command="${command}"`:''} ${extra}>${ico?icon(ico):''}${label}</button>`;
  const toggle = (key,label) => `<label class="switch"><input type="checkbox" data-setting="${key}" aria-label="${escape(label)}"><span class="switch-track"></span></label>`;
  const row = (title,description,control) => `<div class="setting-row"><div class="setting-text"><span>${title}</span><p>${description}</p></div>${control}</div>`;
  const select = (key,label,options=[],extra='') => `<div class="field"><label for="field-${key}">${label}</label><select id="field-${key}" data-setting="${key}" ${extra}>${options.map(([v,l])=>`<option value="${v}">${l}</option>`).join('')}</select></div>`;
  const range = (key,label,min,max,step,unit,help='') => `<div class="range-setting"><div class="range-heading"><label for="range-${key}">${label}</label><output data-output="${key}" data-unit="${unit}"></output></div><input type="range" id="range-${key}" data-setting="${key}" min="${min}" max="${max}" step="${step}" data-unit="${unit}"><div class="range-bounds"><span>${min} ${unit}</span><span>${max} ${unit}</span></div>${help?`<p class="range-help">${help}</p>`:''}</div>`;
  const note = text => `<div class="info-note">${icon('info')}<span>${text}</span></div>`;
  const cardHeader = (title,description='',extra='') => `<div class="card-header"><div><h2>${title}</h2>${description?`<p>${description}</p>`:''}</div>${extra}</div>`;
  const profiles = (large=false) => Object.entries(profileInfo).map(([key,[ico,title,sub,description]])=>`<button class="profile-option ${large?'profile-large':''}" data-profile="${key}" aria-pressed="false">${icon(ico)}<span><strong>${title}</strong><small>${large?description:sub}</small></span><span class="profile-check" aria-hidden="true"></span></button>`).join('');
  function channel(flag,title,subtitle,ico,teal=false) {
    const direction=flag===1?'mic':'desktop',setting=flag===1?'microphonePercent':isAndroid()?'playbackPercent':'desktopPercent';
    return `<section class="card channel-card" id="channel-${direction}"><div class="channel-top"><span class="channel-icon ${teal?'teal':''}">${icon(ico)}</span><div class="channel-titles"><h3>${title}</h3><p>${subtitle}</p></div><label class="switch"><input type="checkbox" data-flag="${flag}" aria-label="Activar ${title}"><span class="switch-track"></span></label></div><div class="channel-status"><span class="channel-state"><span class="status-dot"></span><span id="${direction}-status">Apagado</span></span><span class="mono"><span id="${direction}-db">—</span> <span class="subtle">dBFS</span></span></div><div class="meter ${teal?'teal':''}" role="meter" aria-label="Nivel de ${title}" aria-valuemin="-96" aria-valuemax="0" aria-valuenow="-96" id="meter-${direction}"><span class="meter-fill"></span></div><div class="meter-scale"><span>−60</span><span>−36</span><span>−18</span><span>−6</span><span>0</span></div><div class="channel-level">${icon('volume')}${flag===1&&!isAndroid()?`<span class="small muted">Ganancia controlada desde el teléfono</span>`:`<input type="range" data-setting="${setting}" min="0" max="${flag===1?200:100}" step="1" data-unit="%" aria-label="${flag===1?'Ganancia del micrófono':'Volumen del audio del PC'}"><output data-output="${setting}" data-unit="%"></output>`}</div></section>`;
  }
  function overviewPage() {
    return `<section class="card connection-hero"><div class="hero-intro"><span class="pill accent" id="hero-pill">${icon('shield')}TU SESIÓN, TU CONTROL</span><h2 id="hero-title">Todo empieza con una conexión.</h2><p id="hero-description">Conecta tu teléfono y convierte tus dispositivos en un solo espacio de audio.</p>${button('Configurar conexión','','text','arrow','data-go="connection"')}</div><div class="link-visual" aria-hidden="true"><div class="device-node"><span>${icon('monitor')}</span><span>Tu PC</span></div><div class="link-center"><span>${icon('arrows')}</span></div><div class="device-node"><span>${icon('phone')}</span><span>Tu teléfono</span></div></div></section><div class="section-title"><h2>Canales de audio</h2><span class="small muted">Control independiente · uso simultáneo</span></div><div class="grid two">${channel(1,'Micrófono del teléfono','TELÉFONO → PC','mic')}${channel(2,'Audio del PC','PC → TELÉFONO','headphones',true)}</div><div class="quick-actions"><p class="hint">Cada dispositivo autoriza sus canales. Cambiar un ajuste no activa la captura.</p><div class="button-group">${button('Activar ambos','both','ghost','arrows')}${button('Pausar todo','pause','ghost','pause')}</div></div><div class="section-title"><h2>Tu conexión, en tiempo real</h2>${button('Ver detalles','','text','arrow','data-go="stats"')}</div><div class="stats-grid">${statCard('clock','Ida y vuelta','rtt','ms','Tiempo de red medido')}${statCard('wave','Variación de llegada','jitter','ms','Entre bloques de audio')}${statCard('upload','Datos enviados','txRate','kB/s','Tráfico de esta sesión')}${statCard('download','Datos recibidos','rxRate','kB/s','Tráfico de esta sesión')}</div><div class="section-title"><h2>Encuentra tu sonido</h2>${button('Todos los perfiles','','text','arrow','data-go="profiles"')}</div><div class="profiles-inline">${profiles()}</div>`;
  }
  function statCard(ico,label,key,unit,help) {return `<div class="stat-card"><div class="stat-label">${icon(ico)}${label}</div><div class="stat-value"><span data-stat="${key}">—</span><small>${unit}</small></div><div class="stat-note">${help}</div></div>`;}
  function audioPage() {
    const android=isAndroid();
    const routes=android?`<section class="card">${cardHeader('Micrófono del teléfono','Elige la entrada y su modo de captura.',icon('mic'))}<div class="stack">${select('inputDeviceId','Entrada del micrófono',[],'data-devices="input"')}${select('microphoneSource','Modo de captura',[['mic','Micrófono'],['voiceCommunication','Comunicación de voz'],['voiceRecognition','Reconocimiento de voz'],['unprocessed','Sin procesamiento del sistema'],['camcorder','Cámara']])}${range('microphonePercent','Ganancia del micrófono',0,200,1,'%')}${note('Pausa el micrófono antes de cambiar su dispositivo, fuente o efectos del sistema.')}<p class="small-status" id="input-route-status"></p></div></section><section class="card">${cardHeader('Escucha en el teléfono','Escoge dónde reproducir el audio del PC.',icon('headphones'))}<div class="stack">${select('outputDeviceId','Dispositivo de salida',[],'data-devices="output"')}${range('playbackPercent','Volumen de reproducción',0,100,1,'%')}${range('loudnessGainMb','Realce de volumen',0,3000,100,'mB','100 mB equivalen a 1 dB. Un realce alto puede saturar la señal.')}${note('El volumen y el realce se aplican durante la sesión. Pausa la recepción para cambiar la salida.')}<p class="small-status" id="output-route-status"></p></div></section>`:
      `<section class="card">${cardHeader('Audio que compartes','Captura directa de la salida habitual de Windows.',icon('monitor'))}<div class="stack">${select('captureScope','Origen de la captura',[['endpoint','Salida de Windows · recomendado'],['application','Una aplicación'],['system','Todas las salidas y aplicaciones · avanzado']])}<div id="capture-process-field" hidden>${select('captureProcessId','Aplicación que quieres compartir',[],'data-devices="applications"')}${button('Actualizar aplicaciones','refreshApplications','text','refresh')}</div>${select('captureDeviceId','Salida de Windows',[],'data-devices="capture"')}<p class="field-hint">Elige la salida donde escuchas TruckAudioSim o tus aplicaciones. La captura global puede mezclar la señal original de una salida virtual con la señal ya procesada.</p>${range('desktopPercent','Nivel enviado al teléfono',0,100,1,'%')}${note('Pausa el audio del PC para cambiar su captura. El micrófono puede seguir funcionando.')}<p class="small-status" id="capture-route-lock"></p></div></section><section class="card">${cardHeader('Destino del micrófono','Envía la voz del teléfono a tus aplicaciones.',icon('mic'))}<div class="stack">${select('microphoneMode','Tipo de destino',[['integrated','Entrada propia OscumaAudio'],['existing','Dispositivo existente']])}${select('existingMicrophoneId','Entrada de micrófono',[],'data-devices="microphone"')}<p class="field-hint">Selecciona la misma entrada que usarás en Discord, el juego o tu aplicación de llamadas.</p><p class="small-status" id="microphone-route-status"></p><p class="field-hint" id="microphone-route-lock">Pausa solo el micrófono para cambiar su destino; puedes seguir escuchando el PC.</p><div>${button('Instalar micrófono propio','installMicrophone','ghost','download')}</div></div></section>`;
    return `<div class="stack"><div class="split-heading"><div><h2>Rutas de audio</h2><p>Selecciona las entradas y salidas para cada dirección.</p></div>${button('Actualizar','refreshDevices','ghost','refresh')}</div><div class="grid two">${routes}</div>${android?androidPlayback():windowsMonitor()}${android?hardwareEffects():''}<section class="card" id="recording-card">${cardHeader('Grabar esta sesión','Archivos WAV locales, solo de los canales que hayas activado.',icon('record'))}<div class="field-row"><div class="field"><label for="record-direction">Señal que quieres guardar</label><select id="record-direction"><option value="mic">Micrófono del teléfono</option><option value="desktop">Audio del PC</option>${android?'':'<option value="both">Ambos, en archivos separados</option>'}</select></div><div class="field"><label>Formato</label><input value="WAV · PCM16" readonly aria-label="Formato de grabación"></div></div><div class="button-group mt">${button('Grabar','startRecording','ghost','record')}${button('Detener','stopRecording','ghost','pause')}${button('Guardar archivo','exportRecording','ghost','download')}</div><p id="recording-status" class="small-status mt-small">No hay una grabación en curso.</p></section></div>`;
  }
  function windowsMonitor() {return `<section class="card">${cardHeader('Escúchate en el PC','Monitor de voz independiente del micrófono que reciben tus aplicaciones.',toggle('monitorEnabled','Activar monitor de voz'))}<div class="grid two">${select('monitorDeviceId','Salida del monitor',[],'data-devices="monitor"')}${range('monitorPercent','Volumen del monitor',0,100,1,'%')}</div><p class="small-status" id="monitor-route-status"></p></section>`;}
  function androidPlayback() {return `<section class="card">${cardHeader('Estabilidad de reproducción','Ajusta el margen de audio en el teléfono.',icon('wave'))}<div class="grid two"><div>${range('bufferScale','Tamaño de búfer',1,10,1,'×','Un búfer mayor da más margen a una red irregular. Pausa la recepción para cambiar la base.')}</div><div>${row('Búfer adaptativo','Aumenta el margen ante vaciados reales del reproductor.',toggle('adaptiveBuffer','Activar búfer adaptativo'))}<p class="small-status mt" id="playback-info"></p></div></div></section>`;}
  function hardwareEffects() {return `<section class="card">${cardHeader('Procesamiento del teléfono','Efectos del sistema, según disponibilidad del dispositivo.',icon('shield'))}${row('Cancelación de eco','Reduce el audio del altavoz que vuelve a entrar al micrófono.',toggle('echoCancellation','Cancelación de eco'))}${row('Supresión de ruido','Usa el efecto de reducción de ruido que ofrece Android.',toggle('noiseSuppression','Supresión de ruido'))}${row('Ganancia automática del sistema','Deja que el teléfono regule el nivel de captura.',toggle('hardwareAgc','Ganancia automática del sistema'))}<p class="field-hint mt">La disponibilidad depende del teléfono. No combines dos controles automáticos de ganancia si provocan cambios de volumen.</p></section>`;}
  function processingPage() {
    const p=source(),mic=isAndroid();
    return `<div class="stack"><section class="card"><div class="card-header"><div class="processing-title">${icon(mic?'mic':'monitor')}<div><h2>${mic?'Micrófono → PC':'Audio del PC → teléfono'}</h2><p>Procesamiento en el dispositivo que envía la señal.</p></div></div>${toggle(`${p}.enabled`,'Activar procesamiento de audio')}</div>${note(`Configura ${mic?'el audio del PC en Windows':'el micrófono en Android'}. Cada señal se procesa una vez, antes de enviarse.`)}${range(`${p}.gainDb`,'Ganancia de entrada',-24,24,1,'dB')}</section><section class="card">${cardHeader('Ecualizador de 10 bandas','Ajusta la ganancia de cada banda entre −12 y +12 dB.',button('Restablecer','resetEq','small-button ghost','refresh'))}<div class="eq-axis"><span>+12 dB</span><span>Ganancia por banda</span><span>−12 dB</span></div><svg class="eq-chart" viewBox="0 0 600 125" preserveAspectRatio="none" role="img" aria-label="Ganancia configurada en las diez bandas del ecualizador"><path class="eq-grid" d="M0 10H600M0 35H600M0 90H600M0 115H600"/><path class="eq-center" d="M0 62.5H600"/><path class="eq-area" id="eq-area"/><path class="eq-curve" id="eq-curve"/></svg><div class="eq-sliders">${['31','63','125','250','500','1k','2k','4k','8k','16k'].map((label,i)=>`<div class="eq-band"><output data-output="${p}.eq.${i}" data-unit=""></output><input type="range" data-setting="${p}.eq.${i}" min="-12" max="12" step="1" data-unit="" aria-label="Ecualizador ${label} Hz"><label>${label} Hz</label></div>`).join('')}</div></section><div class="dsp-controls"><section class="card">${cardHeader('Limpieza de la señal','Menos graves innecesarios y silencios más limpios.',icon('wave'))}${range(`${p}.highPassHz`,'Filtro de paso alto',0,300,10,'Hz','0 Hz desactiva el filtro.')}${row('Puerta de ruido','Atenúa los sonidos por debajo del umbral.',toggle(`${p}.gateEnabled`,'Activar puerta de ruido'))}${range(`${p}.gateDb`,'Umbral de la puerta',-90,0,1,'dBFS')}</section><section class="card">${cardHeader('Compresor','Controla las diferencias entre sonidos suaves y fuertes.',toggle(`${p}.compressorEnabled`,'Activar compresor'))}${range(`${p}.compressorThresholdDb`,'Umbral de compresión',-60,0,1,'dBFS')}${range(`${p}.compressorRatio`,'Relación',1,12,.5,':1')}${row('Limitador','Limita los picos para reducir la saturación.',toggle(`${p}.limiterEnabled`,'Activar limitador'))}</section><section class="card">${cardHeader('Ganancia automática','Mantiene un nivel objetivo con cambios graduales.',toggle(`${p}.agcEnabled`,'Activar ganancia automática'))}${range(`${p}.agcTargetDb`,'Nivel objetivo',-30,-3,1,'dBFS')}${note('Comprueba el nivel al hablar. El control automático puede elevar también el ruido de fondo.')}</section>${mic?`<section class="card">${cardHeader('Control de señal','Los ajustes se aplican durante la sesión.',icon('shield'))}<div class="detail-list"><div class="detail-item">${icon('check')}<span>Desactiva el procesamiento para escuchar la señal sin estos efectos.</span></div><div class="detail-item">${icon('check')}<span>La ganancia del micrófono sigue teniendo su control independiente.</span></div><div class="detail-item">${icon('check')}<span>Al pausar el canal se detiene la captura, no solo su volumen.</span></div></div></section>`:`<section class="card">${cardHeader('Imagen estéreo','Coloca y amplía la señal de izquierda a derecha.',icon('headphones'))}${range(`${p}.balance`,'Balance',-100,100,5,'%','−100: izquierda · 0: centro · +100: derecha')}${range(`${p}.width`,'Amplitud estéreo',0,200,5,'%','0: mono · 100: original · 200: imagen más amplia')}</section>`}</div></div>`;
  }
  function qualityCard() {
    const p=isAndroid()?'micQuality':'desktopQuality';
    return `<section class="card" id="quality-card">${cardHeader('Calidad de transmisión','El formato de la señal que envías desde este dispositivo.',icon('wave'))}<div class="grid two">${select(`${p}.codec`,'Codificación',[['pcm','PCM · sin compresión'],['opus','Opus · comprimido']])}${select(`${p}.frameMs`,'Bloque de Opus',[['10','10 ms'],['20','20 ms']])}</div><div class="grid two mt" id="opus-options"><div>${range(`${p}.bitrateKbps`,'Bitrate de Opus',16,isAndroid()?300:510,1,'kbps')}${range(`${p}.complexity`,'Complejidad del codificador',0,10,1,'','Más complejidad utiliza más CPU para codificar.')}</div><div>${select(`${p}.bandwidthHz`,'Ancho de banda de audio',[['4000','Hasta 4 kHz'],['6000','Hasta 6 kHz'],['8000','Hasta 8 kHz'],['12000','Hasta 12 kHz'],['20000','Hasta 20 kHz']])}<p class="field-hint mt">Este límite se refiere a las frecuencias del sonido. El motor trabaja a 48 kHz y 16 bits, con voz mono y audio del PC estéreo.</p></div></div><p class="field-hint mt">Pausa este canal antes de cambiar su codificación. Opus necesita una versión compatible de OscumaAudio Share en ambos dispositivos.</p><p class="small-status mt-small" id="quality-status"></p></section>`;
  }
  function connectionPage() {
    const android=isAndroid();
    const modes=[['lan','wifi','Red local','Wi-Fi o red USB compartida'],['wifiDirect','direct','Wi-Fi Direct','Enlace entre dispositivos'],['usb','usb','USB mediante ADB','Túnel con depuración USB']];
    const form=android?`<section class="card">${cardHeader('Emparejar con el PC','Introduce los datos que aparecen en Windows.',icon('link'))}<div class="stack"><div class="field-row"><div class="field"><label for="connect-host">Dirección del PC</label><input id="connect-host" type="text" inputmode="decimal" autocomplete="off" spellcheck="false" placeholder="192.168.1.100"></div><div class="field"><label for="connect-port">Puerto</label><input id="connect-port" type="number" min="1024" max="65535" value="49821"></div></div><div class="field"><label for="connect-code">Código de emparejamiento</label><textarea id="connect-code" class="code-field mono" rows="3" autocapitalize="off" autocomplete="off" spellcheck="false" placeholder="Pega el código de tu PC"></textarea></div><div class="button-group">${button('Conectar al PC','connectForm','primary','link')}${button('Escanear QR','scanPairing','ghost','phone')}</div>${note('El PC se recuerda después de conectar. Al volver a abrir se recuperan los canales que dejaste activos, después de verificar su identidad.')}<p class="small-status" id="remembered-peer-status"></p><div class="button-group">${button('Olvidar PC','forgetPairing','subtle-button')}${button('Continuar en segundo plano','minimizeToBackground','ghost','phone')}</div></div></section>`:`<section class="card">${cardHeader('Comparte el código con tu teléfono','Inicia el servidor y empareja desde Android.',icon('link'))}<div class="stack"><div class="field-row"><div><span class="field-label">Direcciones de este PC</span><div class="address-list" id="addresses"></div></div><div class="field"><label for="field-port">Puerto</label><input id="field-port" data-setting="port" type="number" min="1024" max="65535"></div></div><div class="field"><label for="pair-code">Código de este PC</label><textarea id="pair-code" class="code-field mono" rows="3" readonly placeholder="Inicia el servidor para obtener un código."></textarea></div><div class="button-group">${button('Copiar código','copyPairCode','ghost','copy')}${button('Mostrar QR','showQr','ghost','phone')}${button('Código compatible','legacyPairCode','subtle-button')}</div>${note('El emparejamiento y los canales elegidos se recuerdan en este PC. El código se protege localmente y no se incluye al exportar ajustes.')}<div class="button-group">${button('Restablecer emparejamiento','forgetPairing','subtle-button')}</div></div></section>`;
    return `<div class="stack"><div class="mode-grid">${modes.map(([mode,ico,title,desc])=>`<button class="mode-button" data-mode="${mode}" aria-pressed="false">${icon(ico)}<span><strong>${title}</strong><small>${desc}</small></span></button>`).join('')}</div><div id="mode-lan" class="mode-detail">${note('Conecta el PC y el teléfono a la misma red. Si Windows lo solicita, permite la conexión en tu red privada.')}</div><section class="card mode-detail" id="mode-wifiDirect" hidden>${cardHeader('Wi-Fi Direct','Prepara el enlace antes de emparejar el audio.',icon('direct'))}${android?`<div class="field"><label for="direct-peer">PC disponible</label><select id="direct-peer"></select></div><div class="button-group mt">${button('Buscar PCs','discoverDirect','ghost','refresh')}${button('Enlazar PC','connectDirect','primary','link')}${button('Cerrar enlace','disconnectDirect','ghost')}${button('Ajustes Wi-Fi','openWifiSettings','subtle-button')}${button('Ubicación','openLocationSettings','subtle-button')}</div>`:`<div class="button-group">${button('Preparar Wi-Fi Direct','connection.wifiDirect','primary','direct')}${button('Actualizar red','connection.refresh','ghost','refresh')}</div>`}<p class="connection-status" id="direct-status"></p></section><section class="card mode-detail" id="mode-usb" hidden>${cardHeader('Conexión por USB',android?'Usa el túnel ADB preparado en Windows.':'Prepara el enlace con el teléfono desde este panel.',icon('usb'))}${android?note('Este modo usa 127.0.0.1 y el mismo puerto del túnel ADB. Si compartes Internet por USB, elige Red local e introduce la dirección del PC en esa red.'):`<div class="stack"><div class="copy-row"><div class="field"><label for="adb-path">Android Platform-Tools</label><input id="adb-path" readonly placeholder="Selecciona adb.exe o detecta su instalación"></div>${button('Seleccionar','connection.chooseAdb','ghost')}${button('Detectar','connection.detectAdb','ghost')}</div><div class="field"><label for="usb-phone">Teléfono autorizado</label><select id="usb-phone"></select></div><div class="button-group">${button('Buscar teléfonos','connection.listPhones','ghost','refresh')}${button('Preparar USB','connection.usb','primary','usb')}</div>${note('El modo ADB requiere depuración USB y que autorices tu PC en el teléfono. Platform-Tools se selecciona desde su instalación local.')}</div>`}<p class="connection-status" id="usb-status"></p></section>${form}<section class="card">${cardHeader('Estado de la conexión','Los mensajes del motor aparecen aquí.',icon('shield'))}<p class="connection-status" id="connection-status"></p><p class="small-status mt" id="connection-notice"></p></section></div>`;
  }
  function profilesPage() {return `<div class="stack"><div class="grid two">${profiles(true)}</div>${note('Los perfiles modifican los ajustes de sonido del dispositivo actual. Nunca conectan una sesión, encienden el micrófono ni cambian sus permisos.')}<section class="card">${cardHeader('Conserva tu configuración','Guarda un archivo JSON o carga uno que hayas exportado.',icon('layers'))}<div class="button-group">${button('Exportar ajustes','saveSettingsFile','primary','download')}${button('Importar ajustes','chooseSettingsFile','ghost','upload')}${button('Ver JSON','exportSettings','subtle-button')}${button('Pegar JSON','importSettings','subtle-button')}</div><p class="field-hint mt">Los archivos contienen preferencias, no códigos de emparejamiento. Los ajustes exclusivos de otro dispositivo se omiten al importar.</p></section></div>`;}
  function statsPage() {return `<div class="stack"><div class="stats-grid">${statCard('clock','Ida y vuelta','rtt','ms','No es latencia audible')}${statCard('wave','Variación de llegada','jitter','ms','No es pérdida de red')}${statCard('upload','Datos enviados','txRate','kB/s','Ritmo de esta sesión')}${statCard('download','Datos recibidos','rxRate','kB/s','Ritmo de esta sesión')}</div><section class="card">${cardHeader('Tráfico de la sesión','Historial local de los últimos 60 puntos.',`<div class="legend"><span>Enviado</span><span>Recibido</span></div>`)}<div id="traffic-empty" class="chart-empty">Las mediciones aparecerán durante una sesión.</div><svg id="traffic-chart" class="history-chart" viewBox="0 0 700 180" preserveAspectRatio="none" role="img" aria-label="Tráfico enviado y recibido de la sesión" hidden><path class="eq-grid" d="M0 30H700M0 90H700M0 150H700"/><path id="traffic-tx" class="history-line"/><path id="traffic-rx" class="history-secondary"/></svg><div class="range-bounds"><span id="traffic-chart-scale">Escala automática</span><span>Ahora</span></div></section><div class="grid two"><section class="card">${cardHeader('Detalle de la sesión')}<table class="metric-table"><tbody><tr><td>Tiempo conectado</td><td id="stat-uptime">—</td></tr><tr><td>Datos enviados</td><td id="stat-tx-total">—</td></tr><tr><td>Datos recibidos</td><td id="stat-rx-total">—</td></tr><tr><td>Bloques en cola</td><td id="stat-queued">—</td></tr><tr><td>Bloques descartados localmente</td><td id="stat-dropped">—</td></tr><tr><td>Vaciados del reproductor</td><td id="stat-underruns">—</td></tr></tbody></table></section><section class="card">${cardHeader('Señal y transporte')}<table class="metric-table"><tbody><tr><td>Pico del micrófono</td><td id="stat-mic-peak">—</td></tr><tr><td>RMS del micrófono</td><td id="stat-mic-rms">—</td></tr><tr><td>Pico del audio del PC</td><td id="stat-desktop-peak">—</td></tr><tr><td>RMS del audio del PC</td><td id="stat-desktop-rms">—</td></tr><tr><td>Motor de audio</td><td>48 kHz · 16 bits</td></tr><tr><td>Conexión</td><td>TCP + TLS</td></tr></tbody></table></section></div>${note('Un bloque descartado en una cola local no equivale a un paquete perdido en la red. Los medidores reflejan las muestras que ve la aplicación; no miden el sonido de tus altavoces.')}</div>`;}
  function preferencesPage() {return `<div class="stack"><section class="card">${cardHeader('Apariencia','El mismo espacio, a tu manera.',icon('sun'))}<div class="theme-options">${[['dark','Oscuro'],['light','Claro'],['system','Sistema']].map(([key,label])=>`<button class="theme-option" data-theme-choice="${key}" aria-pressed="false"><span class="theme-preview ${key}"></span>${label}</button>`).join('')}</div>${row('Color de acento','Un toque de color para tus controles.',`<div class="color-options">${[['purple','Morado','#b59aff'],['blue','Azul','#95bdff'],['teal','Menta','#7ddbc4'],['rose','Rosa','#eca6c7']].map(([v,l,c])=>`<button class="color-option" data-accent-choice="${v}" data-color="${c}" aria-label="Color ${l}" title="${l}" aria-pressed="false"></button>`).join('')}</div>`)}${row('Densidad','Elige cuánto espacio quieres entre controles.',select('density','Espaciado',[['comfortable','Cómodo'],['compact','Compacto']]))}${range('fontScale','Tamaño del texto',85,125,5,'%')}${row('Reducir animaciones','Mantén una interfaz más tranquila.',toggle('reduceMotion','Reducir animaciones'))}</section><section class="card">${cardHeader('Comportamiento','Preferencias que respetan tus decisiones.',icon('settings'))}${isAndroid()?`${row('Continuar en segundo plano','Mantiene la conexión sin dejar esta ventana abierta. Puedes pausar o desconectar desde la notificación.',button('Dejar en segundo plano','minimizeToBackground','ghost','phone'))}`:`${row('Cerrar a la bandeja','La X oculta la ventana y mantiene el audio. Usa Salir y desconectar en el icono de la bandeja para terminar.',toggle('closeToTray','Cerrar a la bandeja'))}${row('Minimizar a la bandeja','Oculta la ventana al minimizar. Puedes abrirla desde su icono.',toggle('minimizeToTray','Minimizar a la bandeja'))}${row('Abrir con Windows','Abre la aplicación al entrar a Windows. Si dejaste una sesión activa, recupera el enlace y sus canales guardados.',toggle('startWithWindows','Abrir con Windows'))}`}${row('Cerrar una sesión inactiva','Minutos con ambos canales apagados. 0 desactiva el cierre automático.',`<input type="number" data-setting="idleTimeoutMinutes" min="0" max="${isAndroid()?120:240}" step="1" aria-label="Minutos de inactividad">`)}</section>${isAndroid()?'':`<section class="card">${cardHeader('Atajos de teclado','Controla el audio sin abrir el panel.',toggle('shortcutsEnabled','Activar atajos globales'))}<div id="shortcut-list"></div>${row('Mantener para hablar','Activa el micrófono mientras mantienes el atajo. Al soltarlo se apaga.',toggle('pushToTalk','Activar mantener para hablar'))}</section>`}<section class="card">${cardHeader('Acerca de OscumaAudio Share','Audio local, entre tu PC y tu teléfono.',icon('info'))}<p class="field-hint">La captura y la reproducción adaptan código de Audio Share. Consulta los créditos y licencias incluidos en la aplicación.</p><div class="button-group mt">${button('Créditos y licencias','showLicenses','ghost','info')}${isAndroid()?'':button('Interfaz nativa alternativa','showNativeInterface','subtle-button')}</div></section></div>`;}

  function build() {
    builtPlatform=state.platform;
    $('#navigation').innerHTML=nav.map(([id,ico,label])=>`<button class="nav-button" data-page="${id}" title="${label}" aria-label="${label}">${icon(ico)}<span class="nav-label-text">${label}</span><span class="nav-dot" hidden></span></button>`).join('');
    const pages={overview:overviewPage(),audio:audioPage(),processing:processingPage(),connection:connectionPage(),profiles:profilesPage(),stats:statsPage(),preferences:preferencesPage()};
    pages.audio=`<div class="stack">${qualityCard()}${pages.audio}</div>`;
    $('#pages').innerHTML=Object.entries(pages).map(([id,html])=>`<div class="page" id="page-${id}">${html}</div>`).join('');
    $$('[data-icon]').forEach(el=>el.innerHTML=icon(el.dataset.icon));
    $$('[data-color]').forEach(el=>el.style.setProperty('--swatch',el.dataset.color));
    $('#theme-toggle').innerHTML=icon('sun');
    showPage(currentPage,false);
  }
  function showPage(id,focus=true) {
    const entry=nav.find(n=>n[0]===id);if(!entry)return;currentPage=id;
    $$('.page').forEach(el=>el.classList.toggle('active',el.id===`page-${id}`));
    $$('.nav-button').forEach(el=>{const active=el.dataset.page===id;el.classList.toggle('active',active);el.setAttribute('aria-current',active?'page':'false');$('.nav-dot',el).hidden=!active;});
    $('#breadcrumb').textContent=entry[2];$('#page-title').textContent=entry[3];$('#page-eyebrow').textContent=entry[4];$('#page-description').textContent=entry[5];
    if(focus){$('#main').focus({preventScroll:true});window.scrollTo({top:0,behavior:state.settings.reduceMotion?'instant':'smooth'});}
  }
  function settingValue(input) {return input.type==='checkbox'?input.checked:input.type==='range'||input.type==='number'||/\.(frameMs|bandwidthHz)$/.test(input.dataset.setting)?Number(input.value):input.value;}
  async function updateSetting(path,value) {
    const root=path.split('.')[0],previous=state.settings[root];
    const patch={};if(path.includes('.')){patch[root]=JSON.parse(JSON.stringify(previous ?? (root===source()?dspDefaults:{})));set(patch,path,value);}else patch[root]=value;
    state.settings={...state.settings,...patch};applyAppearance();drawEq();
    try {await send('updateSettings',{patch});}
    catch(error){state.settings[root]=previous;render();toast(error.message,true);send('getState').catch(()=>{});}
  }
  function syncSelect(el,items,defaultLabel='Seleccionar dispositivo…') {
    if(!el||document.activeElement===el)return;
    items=Array.isArray(items)?items:[];
    const signature=JSON.stringify(items.map(i=>[i.id??i.address,i.name??i.label]));
    if(el.dataset.signature===signature)return;el.dataset.signature=signature;
    el.replaceChildren();const blank=new Option(defaultLabel,'');el.add(blank);
    items.forEach(item=>el.add(new Option(String(item.name??item.label??item.id??item.address),String(item.id??item.address??''))));
  }
  function text(id,value) {const el=$(id);if(el)el.textContent=value ?? '';}
  function applyAppearance() {
    const settings=state.settings,root=document.documentElement;
    root.dataset.theme=settings.theme==='system'?(matchMedia('(prefers-color-scheme: light)').matches?'light':'dark'):settings.theme||'dark';
    root.dataset.accent=settings.accent||'purple';root.dataset.density=settings.density||'comfortable';root.dataset.reduceMotion=String(!!settings.reduceMotion);
    root.style.setProperty('--font-scale',String(Math.max(.85,Math.min(1.25,(Number(settings.fontScale)||100)/100))));
    $('#theme-toggle').innerHTML=icon(root.dataset.theme==='dark'?'sun':'moon');
    $$('[data-theme-choice]').forEach(el=>{const v=el.dataset.themeChoice===settings.theme;el.classList.toggle('selected',v);el.setAttribute('aria-pressed',String(v));});
    $$('[data-accent-choice]').forEach(el=>{const v=el.dataset.accentChoice===settings.accent;el.classList.toggle('selected',v);el.setAttribute('aria-pressed',String(v));});
  }
  function render() {
    if(builtPlatform!==state.platform)build();applyAppearance();
    $('#preview-banner').hidden=!state.preview;
    text('#platform-label',isAndroid()?'Android':'Windows');$$('.version').forEach(el=>el.textContent=state.version||'0.1.0-alpha.13');
    const connected=!!state.connected,running=!!state.running;
    $('#connection-badge').className=`status-pill ${connected?'connected':running?'waiting':''}`;
    text('#connection-text',connected?'Conectado':running?'En espera':'Sin conexión');
    text('#session-button-label',running?'Desconectar':isAndroid()?'Conectar al PC':'Iniciar servidor');
    $('#session-button').classList.toggle('danger',running);$('#session-button').classList.toggle('primary',!running);
    $('#session-button').disabled=nativeAvailable&&!cap('canStart',true);
    text('#hero-title',connected?'Tus dispositivos, en sintonía.':running?'Tu conexión está en camino.':'Todo empieza con una conexión.');
    text('#hero-description',connected?'Activa uno o ambos canales. Tú decides qué audio compartes en cada momento.':running?state.status:'Conecta tu teléfono y convierte tus dispositivos en un solo espacio de audio.');
    $$('[data-flag]').forEach(el=>{const flag=Number(el.dataset.flag);el.checked=!!(state.localFlags&flag);const allowed=isAndroid()?true:flag===1?cap('canReceiveMic',true):cap('canSendDesktop',true);el.disabled=flagsPending>0||(nativeAvailable&&(!connected||!allowed));});
    $$('[data-command="both"]').forEach(el=>el.disabled=flagsPending>0||(nativeAvailable&&(!connected||!cap('canDuplex',true))));
    $$('[data-command="pause"]').forEach(el=>el.disabled=nativeAvailable&&!state.localFlags&&flagsPending===0);
    for(const [direction,flag] of [['mic',1],['desktop',2]]){
      const active=!!(state.activeFlags&flag),requested=!!(state.localFlags&flag);
      text(`#${direction}-status`,active?'Transmitiendo':requested?'Esperando al otro dispositivo':'Apagado');
      $(`#channel-${direction}`)?.classList.toggle('active',active);
      const peak=state.stats?.[`${direction}PeakDbfs`];text(`#${direction}-db`,db(peak));
      const meter=$(`#meter-${direction}`);if(meter){const n=number(peak);const level=n==null?-96:Math.max(-96,Math.min(0,n));$('.meter-fill',meter).style.width=`${active?Math.max(0,(level+60)/60*100):0}%`;meter.setAttribute('aria-valuenow',String(level));meter.setAttribute('aria-valuetext',`${db(peak)} dBFS`);}
    }
    $$('select[data-devices]').forEach(el=>syncSelect(el,state.devices?.[el.dataset.devices],['input','output'].includes(el.dataset.devices)?'Predeterminado del sistema':'Seleccionar dispositivo…'));
    $$('[data-setting]').forEach(el=>{
      const value=el.dataset.setting==='existingMicrophoneId'?(get(state.settings,el.dataset.setting)??''):get(state.settings,el.dataset.setting);if(value!=null&&document.activeElement!==el&&!edits.has(el.dataset.setting)){if(el.type==='checkbox')el.checked=!!value;else el.value=String(value);}
      if(el.dataset.setting==='existingMicrophoneId')el.closest('.field').hidden=state.settings.microphoneMode!=='existing';
    });
    $$('[data-output]').forEach(el=>{const input=$(`[data-setting="${el.dataset.output}"]`);const value=input?input.value:get(state.settings,el.dataset.output);el.textContent=`${value??'—'}${el.dataset.unit===':1'?':1':el.dataset.unit?' '+el.dataset.unit:''}`;});
    $$('[data-profile]').forEach(el=>{const active=el.dataset.profile===state.settings.profile;el.classList.toggle('selected',active);el.setAttribute('aria-pressed',String(active));});
    for(const key of ['echoCancellation','noiseSuppression','hardwareAgc']){
      const el=$(`[data-setting="${key}"]`);if(el){el.disabled=nativeAvailable&&!cap(key)&&!el.checked;el.closest('.setting-row').title=el.disabled?'Este dispositivo no ofrece este efecto.':'';}
    }
    const scope=$('[data-setting="captureScope"]');
    if(scope){
      const process=$('#capture-process-field');if(process)process.hidden=state.settings.captureScope!=='application';
      const device=$('[data-setting="captureDeviceId"]');if(device)device.closest('.field').hidden=state.settings.captureScope!=='endpoint';
      const option=$('option[value="application"]',scope);if(option)option.disabled=nativeAvailable&&!cap('perApplicationCapture');
      const systemOption=$('option[value="system"]',scope);if(systemOption)systemOption.disabled=nativeAvailable&&!cap('excludeOwnAudio');
    }
    const quality=state.settings[isAndroid()?'micQuality':'desktopQuality'];
    $('#quality-card').hidden=nativeAvailable&&!quality;
    $('#opus-options').hidden=quality?.codec!=='opus';
    const frame=$(`[data-setting="${isAndroid()?'micQuality':'desktopQuality'}.frameMs"]`);if(frame){frame.closest('.field').hidden=quality?.codec!=='opus';frame.disabled=quality?.codec!=='opus';}
    const activeQuality=isAndroid()?state.activeMicQuality:state.activeQuality;
    text('#quality-status',state.qualityInfo||(activeQuality?`En uso: ${activeQuality.codec==='opus'?`Opus · ${activeQuality.bitrateKbps} kbps · ${activeQuality.frameMs} ms`:'PCM sin compresión'}`:state.connected&&!state.opusNegotiated?'Esta sesión usa el protocolo compatible de PCM. Empareja con el código nuevo para usar Opus.':''));
    if(!quality&&!nativeAvailable){state.settings[isAndroid()?'micQuality':'desktopQuality']={codec:'pcm',bitrateKbps:128,complexity:5,bandwidthHz:20000,frameMs:20};}
    text('#input-route-status',state.audioInfo?.inputRoute||state.audioInfo?.microphone||'');
    text('#output-route-status',state.audioInfo?.outputRoute||'');text('#playback-info',state.audioInfo?.playback||'');
    text('#microphone-route-status',state.microphoneStatus||'');text('#monitor-route-status',state.routeStatus||'');
    const install=$('[data-command="installMicrophone"]');if(install)install.disabled=nativeAvailable&&!cap('canInstallMicrophone',false);
    const exclude=$('[data-setting="excludeOwnAudio"]');if(exclude)exclude.disabled=nativeAvailable&&!cap('excludeOwnAudio');
    if(!isAndroid()){
      const locked=nativeAvailable&&!cap('canChangeRoutes',true);
      const micLocked=nativeAvailable&&!cap('canChangeMicRoute',!locked);
      const captureLocked=nativeAvailable&&!cap('canChangeCaptureRoute',!locked);
      for(const key of ['captureScope','captureProcessId','captureDeviceId']){const input=$(`[data-setting="${key}"]`);if(input)input.disabled=captureLocked;}
      for(const key of ['monitorDeviceId','microphoneMode','existingMicrophoneId','monitorEnabled']){const input=$(`[data-setting="${key}"]`);if(input)input.disabled=micLocked;}
      const port=$('[data-setting="port"]');if(port)port.disabled=locked;
      for(const action of ['refreshDevices','refreshApplications']){const input=$(`[data-command="${action}"]`);if(input)input.disabled=locked;}
      text('#capture-route-lock',captureLocked?'Pausa el audio del PC para cambiar su captura.':'Puedes elegir la salida que quieres compartir.');
      text('#microphone-route-lock',micLocked?'Pausa el micrófono para cambiar su destino. El audio del PC puede seguir activo.':'Puedes elegir una entrada de micrófono sin detener el audio del PC.');
    }
    $$('[data-command="minimizeToBackground"]').forEach(el=>el.disabled=nativeAvailable&&!state.running);
    $$('[data-command="forgetPairing"]').forEach(el=>el.disabled=nativeAvailable&&isAndroid()&&!state.pairing?.remembered);
    renderConnection();renderRecording();renderStats();drawEq();
    if($('#shortcut-list')){
      const shortcuts=state.shortcuts||[{action:'Micrófono',keys:'Ctrl + Alt + M'},{action:'Audio del PC',keys:'Ctrl + Alt + A'},{action:'Pausar todo',keys:'Ctrl + Alt + P'},{action:'Mantener para hablar',keys:'Ctrl + Alt + Espacio'}];
      const signature=JSON.stringify(shortcuts);if($('#shortcut-list').dataset.signature!==signature){$('#shortcut-list').dataset.signature=signature;$('#shortcut-list').innerHTML=shortcuts.map(s=>`<div class="setting-row"><span class="small muted">${escape(s.action)}</span><kbd class="keyboard">${escape(s.keys)}</kbd></div>`).join('');}
    }
  }
  function renderConnection() {
    const connection=state.connection||{},mode=connection.mode||state.settings.connectionMode||'lan';
    $$('[data-mode]').forEach(el=>{const selected=el.dataset.mode===mode;el.classList.toggle('selected',selected);el.setAttribute('aria-pressed',String(selected));el.disabled=nativeAvailable&&(state.running||connection.canSelectMode===false);});
    $$('.mode-detail').forEach(el=>el.hidden=el.id!==`mode-${mode}`);
    text('#connection-status',state.status||'Desconectado');text('#connection-notice',connection.notice||state.notice||'');
    text('#direct-status',connection.directStatus||connection.direct?.status||connection.message||state.direct?.message||'');text('#usb-status',connection.usbStatus||'');
    const code=$('#pair-code');if(code)code.value=state.pairCode||'';
    for(const command of ['copyPairCode','showQr','legacyPairCode'])$$(`[data-command="${command}"]`).forEach(el=>el.disabled=!state.pairCode&&nativeAvailable);
    const addresses=$('#addresses');if(addresses){const list=connection.addresses||[];addresses.replaceChildren();for(const address of list){const chip=document.createElement('span');chip.className='address-chip';chip.textContent=String(address);addresses.append(chip);}if(!list.length){const empty=document.createElement('span');empty.className='small muted';empty.textContent=state.preview?'Disponible al abrir la aplicación':'No hay una dirección disponible.';addresses.append(empty);}}
    const adb=$('#adb-path');if(adb)adb.value=connection.adbPath||'';
    const phone=$('#usb-phone');if(phone){syncSelect(phone,connection.phones,'Selecciona un teléfono…');if(document.activeElement!==phone)phone.value=connection.selectedPhone||'';}
    const peers=connection.peers||connection.direct?.peers||state.direct?.peers||[];syncSelect($('#direct-peer'),peers,'Selecciona un PC…');
    const availability={'connection.chooseAdb':'canSelectAdb','connection.detectAdb':'canDetectAdb','connection.listPhones':'canListPhones','connection.usb':'canPrepareUsb','connection.wifiDirect':'canToggleDirect'};
    for(const [action,key] of Object.entries(availability)){const el=$(`[data-command="${action}"]`);if(el)el.disabled=nativeAvailable&&connection[key]===false;}
    const wifiButton=$('[data-command="connection.wifiDirect"]');if(wifiButton)wifiButton.innerHTML=`${icon('direct')}${connection.directActive?'Cerrar Wi-Fi Direct':'Preparar Wi-Fi Direct'}`;
    const usbButton=$('[data-command="connection.usb"]');if(usbButton)usbButton.innerHTML=`${icon('usb')}${connection.usbMapped?'Retirar túnel USB':'Preparar USB'}`;
    const remembered=state.pairing;
    text('#remembered-peer-status',remembered?.remembered?`PC recordado: ${remembered.host}:${remembered.port}. ${remembered.resumeOnOpen?'Se recuperará la sesión al volver a abrir.':'Pulsa Conectar para usar el emparejamiento guardado.'}`:'Escanea el QR una vez para recordar tu PC.');
    const codeInput=$('#connect-code');
    const host=$('#connect-host'),port=$('#connect-port'),draft=state.pairingDraft;
    if(host){
      host.readOnly=mode!=='lan';
      if(mode==='usb')host.value='127.0.0.1';
      else if(mode==='wifiDirect')host.value=connection.direct?.serverAddress||'';
      else if(nativeSettingsReady&&(host.dataset.transportMode!==mode||host.dataset.edited!=='true'))
        host.value=host.dataset.lanDraft??(state.settings.host||remembered?.host||'');
      host.dataset.transportMode=mode;
    }
    if(port&&nativeSettingsReady&&port.dataset.edited!=='true')port.value=String(state.settings.port||49821);
    if(draft&&$('#connect-code')&&$('#connect-code').dataset.applied!==JSON.stringify(draft)){
      if(host){host.value=draft.host||'';host.dataset.edited='true';if(mode==='lan')host.dataset.lanDraft=host.value;}
      if(port){port.value=String(draft.port||49821);port.dataset.edited='true';}
      $('#connect-code').value=draft.code||'';$('#connect-code').dataset.applied=JSON.stringify(draft);
    }
    const samePeer=remembered?.remembered&&String(host?.value||'').trim().toLowerCase()===String(remembered.host).toLowerCase()&&Number(port?.value)===remembered.port&&mode===remembered.mode;
    if(codeInput)codeInput.placeholder=samePeer?'Emparejamiento guardado. Deja el código vacío para conectar con este PC.':'Pega el código de este PC; el emparejamiento guardado corresponde a otro destino.';
    if(codeInput&&!remembered?.remembered)codeInput.placeholder='Pega el código de tu PC';
    if(remembered?.error){const status=$('#remembered-peer-status');if(status)status.textContent+=' '+remembered.error;}
  }
  function renderRecording() {
    const recording=state.recording||{};const active=!!recording.active;
    $('#recording-card')?.classList.toggle('recording-active',active);
    const file=recording.filename||recording.files?.join(', ')||'';
    text('#recording-status',recording.error||recording.status||(active?`Grabando ${recording.direction==='mic'?'el micrófono':'el audio'} · ${formatBytes(recording.bytes)}`:file?`Grabación guardada: ${file}`:'No hay una grabación en curso.'));
    const start=$('[data-command="startRecording"]'),stop=$('[data-command="stopRecording"]'),exp=$('[data-command="exportRecording"]');
    if(start)start.disabled=nativeAvailable&&(active||!state.activeFlags||!cap('recording',true));if(stop)stop.disabled=nativeAvailable&&!active;
    if(exp){exp.hidden=!isAndroid()&&!cap('recordingExport',false);exp.disabled=nativeAvailable&&(!recording.canExport||active);}
    if($('#record-direction'))$('#record-direction').disabled=active;
  }
  function formatBytes(value) {if(number(value)==null)return '—';if(value<1024)return `${value} B`;if(value<1048576)return `${metric(value/1024,1)} kB`;return `${metric(value/1048576,2)} MB`;}
  function renderStats() {
    const stats=state.stats||{},tx=number(stats.txBytesPerSecond),rx=number(stats.rxBytesPerSecond);
    const fields={rtt:metric(stats.rttMs),jitter:metric(stats.jitterMs),txRate:metric(tx==null?null:tx/1000),rxRate:metric(rx==null?null:rx/1000)};
    $$('[data-stat]').forEach(el=>el.textContent=fields[el.dataset.stat]||'—');
    const seconds=number(stats.uptimeSeconds);text('#stat-uptime',seconds==null?'—':`${Math.floor(seconds/60)} min ${Math.floor(seconds%60)} s`);
    text('#stat-tx-total',formatBytes(stats.txBytes));text('#stat-rx-total',formatBytes(stats.rxBytes));text('#stat-queued',metric(stats.queuedFrames,0));text('#stat-dropped',metric(stats.droppedFrames,0));text('#stat-underruns',metric(stats.underruns,0));
    for(const direction of ['mic','desktop'])for(const kind of ['peak','rms'])text(`#stat-${direction}-${kind}`,`${db(stats[`${direction}${kind==='peak'?'Peak':'Rms'}Dbfs`])} dBFS`);
    const now=Date.now();if(state.connected&&tx!=null&&rx!=null&&now-lastChartAt>=850){samples.push([tx/1000,rx/1000]);if(samples.length>60)samples.shift();lastChartAt=now;}
    if(!state.running&&samples.length){samples.length=0;lastChartAt=0;}
    if($('#traffic-chart')){
      $('#traffic-chart').hidden=samples.length<2;$('#traffic-empty').hidden=samples.length>=2;
      const max=Math.max(1,...samples.flat())*1.15;
      for(const [index,id] of [[0,'#traffic-tx'],[1,'#traffic-rx']])$(id)?.setAttribute('d',samples.map((s,i)=>`${i?'L':'M'}${(i/59*700).toFixed(2)},${(170-s[index]/max*150).toFixed(2)}`).join(' '));
      text('#traffic-chart-scale',samples.length?`0–${metric(max,0)} kB/s`:'Escala automática');
    }
  }
  function drawEq() {
    const eq=get(state.settings,`${source()}.eq`)||dspDefaults.eq;
    const points=eq.map((n,i)=>`${(i/9*600).toFixed(2)},${(62.5-Math.max(-12,Math.min(12,Number(n)||0))*4.375).toFixed(2)}`);
    $('#eq-curve')?.setAttribute('d','M'+points.join(' L'));$('#eq-area')?.setAttribute('d',`M0,62.5 L${points.join(' L')} L600,62.5 Z`);
  }
  function openDialog(title,buildContent) {text('#dialog-title',title);const content=$('#dialog-content');content.replaceChildren();buildContent(content);const dialog=$('#settings-dialog');if(!dialog.open)dialog.showModal();}
  function jsonDialog(json,editable=false) {
    openDialog(editable?'Importar configuración':'Tu configuración',content=>{
      const description=document.createElement('p');description.className='field-hint';description.textContent=editable?'Pega un archivo de ajustes exportado por OscumaAudio Share. El motor validará sus valores antes de aplicarlos.':'Este archivo contiene preferencias. Los códigos de emparejamiento y los permisos de audio no se exportan.';content.append(description);
      const area=document.createElement('textarea');area.value=json||'';area.rows=12;area.spellcheck=false;area.className='mono';area.readOnly=!editable;area.setAttribute('aria-label','Configuración JSON');content.append(area);
      const action=document.createElement('button');action.className='button primary';action.textContent=editable?'Importar ajustes':'Seleccionar texto';
      action.addEventListener('click',async()=>{if(!editable){area.focus();area.select();return;}try{await send('importSettings',{json:area.value});$('#settings-dialog').close();toast('Configuración importada. Los canales conservan su estado.');}catch(error){toast(error.message,true);}});content.append(action);
    });
  }
  async function showQr() {
    if(!state.pairCode)throw new Error('Inicia el servidor para generar un código de emparejamiento.');
    const addresses=state.connection?.addresses||[];
    if(!addresses.length)throw new Error('No hay una dirección disponible. Revisa el tipo de conexión.');
    if(typeof window.qrcode!=='function')throw new Error('No se encontró el generador QR incluido en la aplicación.');
    const dialog=$('#settings-dialog');
    let resizeQr=()=>{};
    dialog.classList.add('qr-dialog');
    openDialog('Empareja con tu teléfono',content=>{
      const label=document.createElement('label');label.className='field';label.textContent='Dirección que usará el teléfono';const choices=document.createElement('select');choices.setAttribute('aria-label','Dirección para el código QR');addresses.forEach(a=>choices.add(new Option(String(a),String(a))));label.append(choices);content.append(label);
      const panel=document.createElement('div');panel.className='qr-panel';content.append(panel);
      const help=document.createElement('p');help.id='qr-instructions';help.className='field-hint';help.textContent='En Android abre Conexión → Escanear QR. Mantén el teléfono vertical y encuadra el cuadrado completo, incluido el borde blanco. Acércalo o aléjalo hasta que se vea nítido. El escaneo rellena los datos; después revisa y pulsa Conectar.';content.append(help);
      let frame=0,lastWidth=-1;
      resizeQr=()=>{
        if(!dialog.open||!panel.isConnected)return;
        const svg=panel.querySelector('svg');if(!svg)return;
        // The white quiet zone is part of the SVG: four complete modules on
        // every side, regardless of CSS size, zoom, theme or window width.
        const units=svg.viewBox.baseVal.width,dpr=window.devicePixelRatio||1;
        const otherHeight=dialog.scrollHeight-panel.offsetHeight;
        const available=Math.min(384,panel.clientWidth,Math.max(200,innerHeight-32-otherHeight));
        // Quantize in screen pixels so DPI scaling never softens the modules.
        const modulePixels=Math.max(1,Math.floor(available*dpr/units));
        const size=units*modulePixels/dpr;
        svg.style.width=`${size}px`;svg.style.height=`${size}px`;
      };
      const scheduleResize=()=>{cancelAnimationFrame(frame);frame=requestAnimationFrame(resizeQr);};
      const observer=new ResizeObserver(entries=>{
        const width=entries[0]?.contentRect.width;
        if(width!==lastWidth){lastWidth=width;scheduleResize();}
      });
      observer.observe(panel);window.addEventListener('resize',scheduleResize);
      dialog.addEventListener('close',()=>{observer.disconnect();cancelAnimationFrame(frame);window.removeEventListener('resize',scheduleResize);dialog.classList.remove('qr-dialog');},{once:true});
      const refresh=()=>{
        const params=new URLSearchParams({v:'1',host:choices.value,port:String(state.settings.port||49821),code:state.pairCode,mode:state.connection?.mode||state.settings.connectionMode||'lan'});
        const code=window.qrcode(0,'M');code.addData(`oscumaaudio://pair?${params}`);code.make();
        panel.innerHTML=code.createSvgTag({cellSize:1,margin:4,title:'Código QR para emparejar OscumaAudio Share'});
        panel.querySelector('svg').setAttribute('aria-describedby',help.id);
        resizeQr();
      };choices.addEventListener('change',refresh);refresh();
    });
    resizeQr();
  }
  async function changeFlags(flags) {
    // Serialize state-dependent edits. Pause is an unconditional reduction and
    // remains available even while another native response is pending.
    if(flagsPending>0&&flags!==0){render();return;}
    flagsPending++;render();
    try{return await send('setFlags',{flags});}finally{flagsPending--;render();}
  }
  async function command(action) {
    if(action==='both')return changeFlags(3);
    if(action==='pause')return changeFlags(0);
    if(action==='connectForm'){const port=Number($('#connect-port').value);return send('connect',{host:$('#connect-host').value.trim(),port,code:$('#connect-code').value.trim(),mode:state.settings.connectionMode||state.connection?.mode||'lan'});}
    if(action==='forgetPairing'){openDialog(isAndroid()?'Olvidar este PC':'Restablecer emparejamiento',content=>{const p=document.createElement('p');p.textContent='Se desconectará la sesión y tendrás que escanear un nuevo código para volver a emparejar.';const confirm=document.createElement('button');confirm.className='button primary';confirm.textContent=isAndroid()?'Olvidar PC':'Restablecer código';confirm.addEventListener('click',async()=>{try{await send('forgetPairing');const code=$('#connect-code');if(code){code.value='';delete code.dataset.applied;}$('#settings-dialog').close();}catch(error){toast(error.message,true);}});content.append(p,confirm);});return;}
    if(action==='connectDirect')return send(action,{address:$('#direct-peer').value});
    if(action==='startRecording')return send(action,{direction:$('#record-direction').value});
    if(action==='resetEq')return updateSetting(`${source()}.eq`,Array(10).fill(0));
    if(action==='showQr')return showQr();
    if(action==='legacyPairCode'){if(!state.legacyPairCode)throw new Error('No hay un código de compatibilidad disponible.');openDialog('Código para versiones anteriores',content=>{const p=document.createElement('p');p.className='field-hint';p.textContent='Este código usa el protocolo original de PCM. Las estadísticas de ida y vuelta y Opus requieren la versión nueva en ambos dispositivos.';const field=document.createElement('textarea');field.value=state.legacyPairCode;field.readOnly=true;field.className='mono';field.setAttribute('aria-label','Código de compatibilidad');content.append(p,field);});return;}
    if(action==='exportSettings'){const data=await send(action);jsonDialog(data.json||'{}');return;}
    if(action==='importSettings'){jsonDialog('',true);return;}
    if(action==='showLicenses'){const data=await send(action);if(data?.text)openDialog('Créditos y licencias',content=>{const area=document.createElement('textarea');area.value=data.text;area.readOnly=true;area.rows=18;area.setAttribute('aria-label','Licencias');content.append(area);});return;}
    return send(action);
  }
  document.addEventListener('click',async event=>{
    const target=event.target.closest('button,a');if(!target)return;
    try {
      if(target.matches('.brand')){event.preventDefault();showPage('overview');return;}
      if(target.dataset.page||target.dataset.go){showPage(target.dataset.page||target.dataset.go);return;}
      if(target.dataset.profile){await send('applyProfile',{name:target.dataset.profile});toast('Perfil aplicado a este dispositivo.');return;}
      if(target.dataset.themeChoice)return updateSetting('theme',target.dataset.themeChoice);
      if(target.dataset.accentChoice)return updateSetting('accent',target.dataset.accentChoice);
      if(target.id==='theme-toggle')return updateSetting('theme',document.documentElement.dataset.theme==='dark'?'light':'dark');
      if(target.dataset.mode){const mode=target.dataset.mode;if(isAndroid())await updateSetting('connectionMode',mode);else await send('connection.mode',{value:mode});if(!nativeAvailable){state.connection.mode=mode;state.settings.connectionMode=mode;render();}return;}
      if(target.id==='session-button'){if(state.running)await send('disconnect');else if(isAndroid())showPage('connection');else await send('connect');return;}
      if(target.dataset.command){target.disabled=true;try{await command(target.dataset.command);}finally{target.disabled=false;render();}}
    } catch(error){toast(error.message||String(error),true);}
  });
  document.addEventListener('change',async event=>{
    const input=event.target;
    try {
      if(input.dataset.flag){const flag=Number(input.dataset.flag),flags=input.checked?state.localFlags|flag:state.localFlags&~flag;await changeFlags(flags);return;}
      if(input.id==='usb-phone'){await send('connection.phone',{value:input.value});return;}
      if(input.dataset.setting){clearTimeout(edits.get(input.dataset.setting));edits.delete(input.dataset.setting);await updateSetting(input.dataset.setting,settingValue(input));return;}
    }catch(error){render();toast(error.message,true);}
  });
  document.addEventListener('input',event=>{
    const input=event.target;
    if(input.id==='connect-host'){input.dataset.edited='true';input.dataset.lanDraft=input.value;}
    if(input.id==='connect-port')input.dataset.edited='true';
    const path=input.dataset.setting;if(!path||input.type!=='range')return;
    $$(`[data-output="${path}"]`).forEach(el=>el.textContent=`${input.value}${el.dataset.unit===':1'?':1':el.dataset.unit?' '+el.dataset.unit:''}`);
    clearTimeout(edits.get(path));edits.set(path,setTimeout(()=>{edits.delete(path);updateSetting(path,settingValue(input));},160));
  });
  window.addEventListener('hashchange',()=>{const id=location.hash.slice(1);if(nav.some(n=>n[0]===id))showPage(id);});
  matchMedia('(prefers-color-scheme: light)').addEventListener('change',applyAppearance);
  document.addEventListener('visibilitychange',()=>{if(!document.hidden)send('getState').catch(()=>{});});
  render();
  send('getState').catch(error=>toast(error.message,true));
})();
