// Tests the actual packaged interface, with an explicit native-bridge fixture.
// Audio, devices and permissions are covered separately by the C#/Java suites.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const http = require('node:http');
const path = require('node:path');
const { createRequire } = require('node:module');
let playwright;
try { playwright = createRequire(path.join(__dirname, 'web/package.json'))('playwright'); }
catch { playwright = require('playwright'); }

const ui = path.resolve(__dirname, '../ui');
const dsp = { enabled:false, gainDb:0, eq:Array(10).fill(0), highPassHz:0, gateEnabled:false, gateDb:-50,
  compressorEnabled:false, compressorThresholdDb:-18, compressorRatio:3, limiterEnabled:false,
  agcEnabled:false, agcTargetDb:-18, balance:0, width:100 };
const quality = { codec:'pcm', bitrateKbps:128, complexity:5, bandwidthHz:20000, frameMs:20 };
function fixture(platform) {
  return { platform, version:'0.1.0-alpha.12', status:'Conectado para la prueba de interfaz',
    running:true,connected:true,localFlags:0,activeFlags:0,
    pairCode:'A'.repeat(32)+':'+ 'B'.repeat(64)+':T2',legacyPairCode:'A'.repeat(32)+':'+ 'B'.repeat(64),
    settings:{theme:'dark',accent:'purple',density:'comfortable',fontScale:100,reduceMotion:true,profile:'balanced',port:49821,
      host:'192.168.1.20',connectionMode:'lan',desktopPercent:100,monitorPercent:100,microphonePercent:100,playbackPercent:100,
      bufferScale:2,loudnessGainMb:0,adaptiveBuffer:false,inputDeviceId:'',outputDeviceId:'',microphoneSource:'mic',
      echoCancellation:false,noiseSuppression:false,hardwareAgc:false,microphoneMode:'existing',existingDeviceId:'steam-render',existingMicrophoneId:'steam-capture',
      captureDeviceId:'speakers',monitorDeviceId:'speakers',excludeOwnAudio:true,monitorEnabled:false,captureScope:'system',captureProcessId:'',
      closeToTray:true,minimizeToTray:false,startWithWindows:false,shortcutsEnabled:false,pushToTalk:false,idleTimeoutMinutes:0,
      mic:dsp,desktop:dsp,micQuality:quality,desktopQuality:quality},
    devices:{capture:[{id:'speakers',name:'Altavoces (Realtek High Definition Audio)'},{id:'steam-render',name:'Altavoces (Steam Streaming Microphone)'},{id:'cable-render',name:'CABLE Input (VB-Audio Virtual Cable)'}],
      monitor:[{id:'speakers',name:'Altavoces (Realtek High Definition Audio)'}],
      microphone:[{id:'steam-capture',name:'Micrófono (Steam Streaming Microphone)'},{id:'physical-capture',name:'Micrófono (Realtek High Definition Audio)'},{id:'cable-capture',name:'CABLE Output (VB-Audio Virtual Cable)'}],input:[{id:'1',name:'Micrófono (prueba)'}],output:[{id:'2',name:'Auriculares (prueba)'}],
      applications:[{id:'123:456',name:'Aplicación de prueba'}]},
    connection:{mode:'lan',addresses:['192.168.1.20'],canSelectMode:true,canStart:true,
      direct:{supported:true,busy:false,ready:true,status:'Enlace de prueba',serverAddress:'192.168.49.1',peers:[{id:'peer',address:'peer',name:'PC de prueba'}]}},
    capabilities:{desktopDsp:platform==='windows',micDsp:platform==='android',canSendDesktop:true,canReceiveMic:true,canDuplex:true,
      canStart:true,canChangeRoutes:true,canInstallMicrophone:false,excludeOwnAudio:true,echoCancellation:true,noiseSuppression:false,
      hardwareAgc:true,perApplicationCapture:true,recording:true,recordingExport:platform==='android',qrPairing:true},
    stats:{rttMs:null,jitterMs:null,txBytes:null,rxBytes:null,txBytesPerSecond:null,rxBytesPerSecond:null,queuedFrames:null,droppedFrames:null,
      micPeakDbfs:null,micRmsDbfs:null,desktopPeakDbfs:null,desktopRmsDbfs:null,uptimeSeconds:null},recording:{active:false,canExport:false},
    shortcuts:[{action:'Micrófono',keys:'Ctrl + Alt + M'}] };
}
async function bridge(page, initial, platform) {
  await page.addInitScript(({initial,platform}) => {
    window.__state=initial;window.__requests=[];window.__listeners=[];window.__heldReplies=[];
    const emit=message=>window.OscumaHost?.receive(message);
    window.__publish=()=>emit({type:'state',state:window.__state});
    const handle=request=>{
      request=typeof request==='string'?JSON.parse(request):request;window.__requests.push(request);
      const {id,action,payload}=request;
      queueMicrotask(()=>{
        let data={};
        if(action==='updateSettings'){
          Object.assign(window.__state.settings,payload.patch);
          if(payload.patch.connectionMode)window.__state.connection.mode=payload.patch.connectionMode;
        }
        if(action==='setFlags'){window.__state.localFlags=payload.flags;window.__state.activeFlags=payload.flags;}
        if(action==='applyProfile')window.__state.settings.profile=payload.name;
        if(action==='connection.mode'){window.__state.connection.mode=payload.value;window.__state.settings.connectionMode=payload.value;}
        if(action==='exportSettings')data={json:JSON.stringify({application:'OscumaAudioShare',schemaVersion:1,settings:{theme:window.__state.settings.theme}})};
        if(action==='disconnect'){window.__state.running=false;window.__state.connected=false;window.__state.localFlags=window.__state.activeFlags=0;}
        const reply=()=>{emit({type:'result',id,ok:true,data});window.__publish();};
        if(action==='setFlags'&&window.__holdFlagReplies)window.__heldReplies.push(reply);else reply();
      });
    };
    if(platform==='windows'){
      window.chrome??={};window.chrome.webview={postMessage:handle,addEventListener:(type,listener)=>window.__listeners.push(listener)};
    } else window.OscumaNative={postMessage:handle};
  },{initial,platform});
}

async function assertQrPresentation(page) {
  await page.waitForFunction(()=>{
    const svg=document.querySelector('.qr-panel svg');
    return svg&&svg.style.width&&svg.getBoundingClientRect().width>0;
  });
  // ResizeObserver updates on the next animation frame after a viewport change.
  await page.evaluate(()=>new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve))));
  const qr=await page.locator('.qr-panel svg').evaluate(svg=>{
    const bounds=svg.getBoundingClientRect(),black=svg.querySelector('path').getBBox(),units=svg.viewBox.baseVal.width;
    return {width:bounds.width,height:bounds.height,left:bounds.left,right:bounds.right,top:bounds.top,bottom:bounds.bottom,
      viewportWidth:innerWidth,viewportHeight:innerHeight,units,dpr:devicePixelRatio,
      quiet:[black.x,black.y,units-black.x-black.width,units-black.y-black.height],
      fill:getComputedStyle(svg.querySelector('path')).fill,background:getComputedStyle(svg.querySelector('rect')).fill,
      rendering:getComputedStyle(svg).shapeRendering,forcedColors:getComputedStyle(svg).forcedColorAdjust,
      border:getComputedStyle(svg).borderTopWidth,radius:getComputedStyle(svg).borderTopLeftRadius};
  });
  assert.deepEqual(qr.quiet,[4,4,4,4],'The SVG itself must retain a full four-module white quiet zone on every side');
  assert.ok(Math.abs(qr.width-qr.height)<0.02,'QR must remain square');
  const modulePixels=qr.width*qr.dpr/qr.units;
  assert.ok(Math.abs(modulePixels-Math.round(modulePixels))<0.01,`QR modules are blurred by fractional pixel scaling: ${modulePixels}`);
  assert.ok(qr.left>=0&&qr.right<=qr.viewportWidth+1&&qr.top>=0&&qr.bottom<=qr.viewportHeight+1,
    `Complete QR must fit in the visible viewport: ${JSON.stringify(qr)}`);
  assert.equal(qr.fill,'rgb(0, 0, 0)');assert.equal(qr.background,'rgb(255, 255, 255)');
  assert.equal(qr.rendering.toLowerCase(),'crispedges');assert.equal(qr.forcedColors,'none');
  assert.equal(qr.border,'0px');assert.equal(qr.radius,'0px','Rounded CSS must not crop the quiet zone');
  assert.equal(await page.getByRole('img',{name:'Código QR para emparejar OscumaAudio Share'}).count(),1,
    'The pairing image must have an accessible name');
  assert.equal(await page.locator('.qr-panel svg').getAttribute('aria-describedby'),'qr-instructions');
  return qr;
}

(async()=>{
  const server=http.createServer((req,res)=>{
    const pathname=new URL(req.url,'http://localhost').pathname;
    const file=path.join(ui,pathname==='/'?'index.html':pathname);
    if(!file.startsWith(ui+path.sep)){res.writeHead(403).end();return;}
    try{res.setHeader('Content-Type',file.endsWith('.js')?'text/javascript':file.endsWith('.css')?'text/css':'text/html');res.end(fs.readFileSync(file));}
    catch{res.writeHead(404).end();}
  });
  await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
  const url=`http://127.0.0.1:${server.address().port}/`;
  const browser=await playwright.chromium.launch({headless:true,...(process.env.OAS_BROWSER_EXECUTABLE?{executablePath:process.env.OAS_BROWSER_EXECUTABLE}:{}),args:['--no-sandbox']});
  const errors=[];
  try{
    for(const platform of ['windows','android']){
      const page=await browser.newPage({viewport:{width:platform==='windows'?1280:390,height:900}});
      page.on('pageerror',error=>errors.push(`${platform}: ${error.message}`));
      page.on('console',message=>{if(message.type()==='error')errors.push(`${platform}: ${message.text()}`);});
      await bridge(page,fixture(platform),platform);await page.goto(url);await page.locator('#connection-text').getByText('Conectado',{exact:true}).waitFor();
      assert.equal(await page.locator('#preview-banner').isVisible(),false);
      assert.equal(await page.locator('[data-stat="rtt"]').first().textContent(),'—','Missing measurements must never become fabricated zeroes');
      await page.locator('[data-command="both"]').click();
      await page.waitForFunction(()=>window.__state.localFlags===3);
      assert.equal(await page.locator('[data-flag="1"]').isChecked(),true);
      assert.equal(await page.locator('[data-flag="2"]').isChecked(),true);
      // A delayed native reply must not let a second toggle re-enable a channel
      // by calculating its mask from an obsolete state. Pause remains immediate.
      await page.evaluate(()=>window.__holdFlagReplies=true);
      await page.locator('[data-flag="1"]').click();
      assert.equal(await page.locator('[data-flag="2"]').isDisabled(),true);
      const beforeRace=await page.evaluate(()=>window.__requests.filter(r=>r.action==='setFlags').length);
      await page.evaluate(()=>{const input=document.querySelector('[data-flag="2"]');input.checked=false;input.dispatchEvent(new Event('change',{bubbles:true}));});
      assert.equal(await page.evaluate(()=>window.__requests.filter(r=>r.action==='setFlags').length),beforeRace);
      await page.locator('[data-command="pause"]').click();
      await page.waitForFunction(()=>window.__state.localFlags===0);
      await page.evaluate(()=>{window.__holdFlagReplies=false;window.__heldReplies.splice(0).forEach(reply=>reply());});
      await page.locator('[data-command="both"]').click();
      await page.waitForFunction(()=>window.__state.localFlags===3);
      await page.locator('[data-flag="1"]').uncheck();
      await page.waitForFunction(()=>window.__state.localFlags===2);
      assert.equal(await page.locator('[data-flag="2"]').isChecked(),true,'Mic toggle must preserve desktop channel');
      await page.locator('[data-page="processing"]').click();
      const source=platform==='windows'?'desktop':'mic';
      await page.locator(`[data-setting="${source}.enabled"]`).check();
      await page.locator(`[data-setting="${source}.eq.4"]`).fill('6');
      await page.locator(`[data-setting="${source}.eq.4"]`).dispatchEvent('change');
      await page.waitForFunction(source=>window.__state.settings[source].eq[4]===6,source);
      assert.equal(await page.evaluate(()=>window.__state.localFlags),2,'DSP edits must not activate a channel');
      await page.locator('[data-page="audio"]').click();
      const qualityKey=platform==='windows'?'desktopQuality':'micQuality';
      await page.locator(`[data-setting="${qualityKey}.codec"]`).selectOption('opus');
      await page.locator('#opus-options').waitFor({state:'visible'});
      assert.equal(await page.locator(`[data-setting="${qualityKey}.bitrateKbps"]`).getAttribute('max'),platform==='windows'?'510':'300');
      await page.locator(`[data-setting="${qualityKey}.frameMs"]`).selectOption('10');
      await page.waitForFunction(k=>window.__state.settings[k].frameMs===10,qualityKey);
      if(platform==='windows'){
        await page.evaluate(()=>{
          window.__state.localFlags=2;window.__state.activeFlags=2;
          Object.assign(window.__state.capabilities,{canChangeRoutes:false,canChangeMicRoute:true,canChangeCaptureRoute:false});
          window.__publish();
        });
        assert.equal(await page.locator('[data-setting="microphoneMode"]').isEnabled(),true,'Listening to the PC must not lock the paused microphone destination');
        assert.equal(await page.locator('[data-setting="captureScope"]').isDisabled(),true,'An active capture route stays locked until paused');
        assert.equal(await page.locator('[data-setting="port"]').isDisabled(),true,'Changing the listening port still needs a stopped server');
        const micInput=page.getByLabel('Entrada de micrófono',{exact:true});
        assert.equal(await page.locator('[data-setting="existingDeviceId"]').count(),0,'The internal render route must never be offered as a selectable microphone');
        assert.equal(await micInput.inputValue(),'steam-capture','Restore the selected recording endpoint, not its internal playback endpoint');
        assert.deepEqual(await micInput.locator('option').evaluateAll(options=>options.map(option=>[option.value,option.textContent])),[
          ['', 'Seleccionar dispositivo…'],
          ['steam-capture','Micrófono (Steam Streaming Microphone)'],
          ['physical-capture','Micrófono (Realtek High Definition Audio)'],
          ['cable-capture','CABLE Output (VB-Audio Virtual Cable)']
        ],'The microphone destination must contain recording inputs only, even when outputs are available elsewhere');
        assert.match(await page.locator('[data-setting="captureDeviceId"]').textContent(),/Altavoces \(Steam Streaming Microphone\)/,'Render endpoints remain available for desktop capture');
        await micInput.selectOption('cable-capture');
        await page.waitForFunction(()=>window.__state.settings.existingMicrophoneId==='cable-capture');
        assert.deepEqual(await page.evaluate(()=>window.__requests.findLast(r=>r.action==='updateSettings').payload.patch),
          {existingMicrophoneId:'cable-capture'},'Choosing a microphone sends its capture ID only; the native host resolves the render route');
        assert.equal(await page.evaluate(()=>window.__state.settings.existingDeviceId),'steam-render','The interface must not guess or overwrite the internal render endpoint');
        await micInput.selectOption('');
        await page.waitForFunction(()=>window.__state.settings.existingMicrophoneId==='');
        assert.equal(await micInput.inputValue(),'','A destination can remain unselected without defaulting to a speaker or the first input');
        await micInput.selectOption('steam-capture');
        await page.waitForFunction(()=>window.__state.settings.existingMicrophoneId==='steam-capture');
        await page.locator('[data-setting="microphoneMode"]').focus();
        await page.evaluate(()=>{window.__state.settings.existingMicrophoneId=null;window.__publish();});
        assert.equal(await micInput.inputValue(),'','Clearing a native selection or importing an empty destination must reset the selector');
        await page.evaluate(()=>{window.__state.settings.existingMicrophoneId='steam-capture';window.__publish();});
        assert.equal(await micInput.inputValue(),'steam-capture');
        assert.equal(await page.evaluate(()=>window.__state.localFlags),2,'Choosing a mic destination must preserve desktop audio without enabling the mic');
        await page.evaluate(()=>{
          window.__state.localFlags=1;window.__state.activeFlags=1;
          Object.assign(window.__state.capabilities,{canChangeMicRoute:false,canChangeCaptureRoute:true});window.__publish();
        });
        assert.equal(await page.locator('[data-setting="microphoneMode"]').isDisabled(),true);
        assert.equal(await micInput.isDisabled(),true,'An active microphone keeps its selected recording input locked');
        assert.equal(await page.locator('[data-setting="captureScope"]').isEnabled(),true,'A paused capture can be changed while the microphone stays active');
        await page.locator('[data-setting="captureScope"]').selectOption('application');
        await page.locator('#capture-process-field').waitFor({state:'visible'});
        await page.locator('[data-setting="captureProcessId"]').selectOption('123:456');
      } else {
        assert.equal(await page.locator('[data-setting="noiseSuppression"]').isDisabled(),true);
        await page.evaluate(()=>{window.__state.settings.noiseSuppression=true;window.__publish();});
        assert.equal(await page.locator('[data-setting="noiseSuppression"]').isEnabled(),true,'An unavailable imported effect can always be turned off');
      }
      await page.locator('[data-page="preferences"]').click();
      if(platform==='windows'){
        assert.equal(await page.locator('[data-setting="closeToTray"]').isChecked(),true);
      } else {
        await page.locator('#page-preferences [data-command="minimizeToBackground"]').click();
        assert.equal(await page.evaluate(()=>window.__requests.findLast(r=>r.action==='minimizeToBackground')?.action),'minimizeToBackground');
      }
      await page.locator('[data-theme-choice="light"]').click();
      await page.waitForFunction(()=>document.documentElement.dataset.theme==='light');
      const originalFont=await page.locator('.setting-text>span').first().evaluate(el=>parseFloat(getComputedStyle(el).fontSize));
      await page.locator('[data-setting="fontScale"]').fill('125');await page.locator('[data-setting="fontScale"]').dispatchEvent('change');
      const enlargedFont=await page.locator('.setting-text>span').first().evaluate(el=>parseFloat(getComputedStyle(el).fontSize));
      assert.ok(Math.abs(enlargedFont/originalFont-1.25)<0.01,'Text scaling must resize the actual labels');
      // System font metrics differ across Windows, Android and CI Linux. A
      // wider fallback previously overflowed the 320px cards at 125% text.
      for(const font of ['', '"DejaVu Sans", sans-serif']){
        await page.evaluate(font=>{document.documentElement.style.fontFamily=font;},font);
        for(const width of [320,390,768,1280]){
          await page.setViewportSize({width,height:900});
          for(const id of ['overview','audio','processing','connection','profiles','stats','preferences']){
            if(id==='profiles'){
              await page.locator('[data-page="overview"]').click();
              await page.locator('[data-go="profiles"]').click();
            } else await page.locator(`[data-page="${id}"]`).click();
            const dimensions=await page.evaluate(()=>({width:innerWidth,document:document.documentElement.scrollWidth}));
            assert.ok(dimensions.document<=dimensions.width+1,`${platform}/${id}/${width}/${font||'system'} overflow ${dimensions.document}`);
          }
        }
      }
      await page.evaluate(()=>document.documentElement.style.removeProperty('font-family'));
      await page.setViewportSize({width:1280,height:900});
      await page.evaluate(()=>{window.__state.devices.capture=[{id:'malicious',name:'<img src=x onerror="window.__injected=true">'}];window.__publish();});
      assert.equal(await page.evaluate(()=>window.__injected),undefined,'Device names must remain text');
      await page.locator('[data-page="connection"]').click();
      if(platform==='windows'){
        const beforeQr=await page.evaluate(()=>({flags:window.__state.localFlags,
          permissions:window.__requests.filter(r=>r.action==='setFlags'||r.action==='connect').length}));
        await page.evaluate(()=>{const original=window.qrcode;window.qrcode=(...args)=>{const code=original(...args),add=code.addData;code.addData=(value,...rest)=>{window.__qrPayload=value;return add.call(code,value,...rest);};return code;};});
        await page.locator('[data-command="showQr"]').click();
        assert.equal(await page.locator('.qr-panel svg').count(),1);
        const payload=new URL(await page.evaluate(()=>window.__qrPayload));
        assert.equal(payload.protocol,'oscumaaudio:');assert.equal(payload.searchParams.get('host'),'192.168.1.20');
        assert.equal(payload.searchParams.get('code'),fixture(platform).pairCode);
        const largeQr=await assertQrPresentation(page);
        assert.ok(largeQr.width>=300,'A normal Windows window must show a larger, readable pairing image');
        for(const width of [768,390,320]){
          await page.setViewportSize({width,height:900});await assertQrPresentation(page);
        }
        await page.setViewportSize({width:768,height:480});await assertQrPresentation(page);
        await page.setViewportSize({width:1280,height:900});
        await page.evaluate(()=>{window.__state.settings.theme='dark';window.__publish();});await assertQrPresentation(page);
        await page.emulateMedia({forcedColors:'active'});await assertQrPresentation(page);
        await page.emulateMedia({forcedColors:'none'});
        // Exercise real browser DPI, including the common Windows 125% scale.
        for(const dpr of [1.25,2]){
          const dpiPage=await browser.newPage({viewport:{width:1280,height:900},deviceScaleFactor:dpr});
          const initial=fixture('windows');initial.settings.fontScale=125;
          await bridge(dpiPage,initial,'windows');await dpiPage.goto(url);
          await dpiPage.locator('#connection-text').getByText('Conectado',{exact:true}).waitFor();
          await dpiPage.locator('[data-page="connection"]').click();await dpiPage.locator('[data-command="showQr"]').click();
          for(const width of [1280,390,320]){
            await dpiPage.setViewportSize({width,height:900});await assertQrPresentation(dpiPage);
          }
          await dpiPage.close();
        }
        if(process.env.OAS_QR_FIXTURES_DIR)
          await require('./qr-render-fixtures.cjs').captureQrFixtures(page,process.env.OAS_QR_FIXTURES_DIR);
        assert.deepEqual(await page.evaluate(()=>({flags:window.__state.localFlags,
          permissions:window.__requests.filter(r=>r.action==='setFlags'||r.action==='connect').length})),beforeQr,
          'Displaying, resizing or selecting a QR must not connect or activate audio');
        await page.keyboard.press('Escape');
        assert.equal(await page.locator('#settings-dialog').evaluate(dialog=>dialog.open),false,'QR remains dismissible by keyboard');
      } else {
        await page.evaluate(()=>{window.__state.settings.port=51234;window.__publish();});
        assert.equal(await page.locator('#connect-port').inputValue(),'51234','The saved non-default port must fill the connection form');
        await page.locator('#connect-port').fill('51999');
        await page.locator('#connect-host').fill('192.168.1.31');
        await page.evaluate(()=>window.__publish());
        assert.equal(await page.locator('#connect-port').inputValue(),'51999','State polling must preserve an edited port');
        await page.evaluate(()=>{window.__state.running=false;window.__state.connected=false;window.__publish();});
        await page.locator('[data-mode="usb"]').click();
        await page.waitForFunction(()=>document.querySelector('#connect-host').readOnly);
        assert.equal(await page.locator('#connect-host').inputValue(),'127.0.0.1','ADB must display its actual loopback address');
        await page.locator('[data-mode="lan"]').click();
        await page.waitForFunction(()=>!document.querySelector('#connect-host').readOnly);
        assert.equal(await page.locator('#connect-host').inputValue(),'192.168.1.31','Switching transports must preserve the edited LAN address');
        await page.evaluate(()=>{window.__state.running=true;window.__state.connected=true;window.__publish();});
        await page.evaluate(()=>{window.__state.pairingDraft={id:'draft-1',host:'192.168.1.30',port:49900,code:'sample',mode:'lan'};window.__publish();});
        assert.equal(await page.locator('#connect-host').inputValue(),'192.168.1.30');
        await page.locator('#connect-host').fill('192.168.1.31');await page.evaluate(()=>window.__publish());
        assert.equal(await page.locator('#connect-host').inputValue(),'192.168.1.31','State polling must not overwrite edits to a scanned pairing form');
        await page.locator('[data-command="connectForm"]').click();
        const request=await page.evaluate(()=>window.__requests.findLast(r=>r.action==='connect'));
        assert.equal(request.payload.host,'192.168.1.31');assert.equal(request.payload.port,49900);
        await page.evaluate(()=>{window.__state.pairing={remembered:true,host:'192.168.1.31',port:49900,mode:'lan',resumeOnOpen:true,savedFlags:3};window.__publish();});
        await page.locator('#connect-code').fill('');
        assert.match(await page.locator('#connect-code').getAttribute('placeholder'),/Deja el código vacío/);
        await page.locator('#connect-host').fill('192.168.1.99');await page.evaluate(()=>window.__publish());
        assert.match(await page.locator('#connect-code').getAttribute('placeholder'),/otro destino/);
        await page.locator('#connect-host').fill('192.168.1.31');
        await page.evaluate(()=>{window.__state.pairing.error='No se pudo guardar el emparejamiento';window.__publish();});
        assert.match(await page.locator('#remembered-peer-status').textContent(),/No se pudo guardar el emparejamiento/);
        assert.match(await page.locator('#remembered-peer-status').textContent(),/192\.168\.1\.31:49900/);
        await page.locator('[data-command="connectForm"]').click();
        assert.equal(await page.evaluate(()=>window.__requests.findLast(r=>r.action==='connect').payload.code),'','A remembered peer connects without revealing or duplicating its secret in the web UI');
        const beforeForget=await page.evaluate(()=>window.__requests.filter(r=>r.action==='forgetPairing').length);
        await page.locator('[data-command="forgetPairing"]').click();
        assert.equal(await page.evaluate(()=>window.__requests.filter(r=>r.action==='forgetPairing').length),beforeForget,'Forgetting must wait for the explicit confirmation button');
        await page.locator('#settings-dialog button').getByText('Olvidar PC',{exact:true}).click();
        await page.waitForFunction(n=>window.__requests.filter(r=>r.action==='forgetPairing').length===n+1,beforeForget);
      }
      await page.locator('[data-page="overview"]').click();await page.locator('[data-command="pause"]').click();
      await page.waitForFunction(()=>window.__state.localFlags===0);
      console.log(`PASS ${platform} native bridge: independent flags, source DSP, Opus ranges, device data, themes, QR, layouts`);
      await page.close();
    }
    const preview=await browser.newPage();await preview.goto(url);await preview.locator('#preview-banner').waitFor({state:'visible'});
    await preview.locator('[data-command="both"]').click();
    assert.equal(await preview.locator('#connection-text').textContent(),'Sin conexión','Preview cannot claim an audio session');
    assert.equal(await preview.locator('[data-flag="1"]').isChecked(),false);
    await preview.close();
    assert.deepEqual(errors,[],'No JavaScript or CSP errors');
    console.log('PASS explicit disconnected preview; no script/CSP failures');
  }finally{await browser.close();server.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
