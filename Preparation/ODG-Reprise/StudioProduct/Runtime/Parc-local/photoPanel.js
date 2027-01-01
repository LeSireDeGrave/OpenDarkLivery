// SPDX-License-Identifier: GPL-3.0-or-later
const labels={
 fr:'Décor|Alpes enneigées|Caméra|Avant|Arrière|Gauche|Droite|Dessus|Cadrer|Champ de vision|Éclairage|Intensité|Exposition|Reflets|Ombres|Orientation|Réinitialiser|Capturer|Transparent|Dossier|Projet|Galerie|Plein écran|Fermer|Glisser pour tourner · Clic droit pour déplacer · Molette pour zoomer|Sur mesure',
 en:'Environment|Snowy Alps|Camera|Front|Rear|Left|Right|Top|Fit|Field of view|Lighting|Intensity|Exposure|Reflections|Shadows|Direction|Reset|Capture|Transparent|Folder|Project|Gallery|Full screen|Close|Drag to orbit · Right drag to pan · Wheel to zoom|Custom',
 de:'Umgebung|Schneealpen|Kamera|Vorne|Hinten|Links|Rechts|Oben|Einpassen|Sichtfeld|Licht|Intensität|Belichtung|Reflexionen|Schatten|Richtung|Zurücksetzen|Aufnehmen|Transparent|Ordner|Projekt|Galerie|Vollbild|Schließen|Ziehen zum Drehen · Rechts ziehen zum Verschieben · Mausrad zum Zoomen|Eigene Größe',
 es:'Entorno|Alpes nevados|Cámara|Frente|Trasera|Izquierda|Derecha|Arriba|Ajustar|Campo de visión|Luz|Intensidad|Exposición|Reflejos|Sombras|Orientación|Restablecer|Capturar|Transparente|Carpeta|Proyecto|Galería|Pantalla completa|Cerrar|Arrastrar para girar · Botón derecho para mover · Rueda para acercar|A medida',
 it:'Ambiente|Alpi innevate|Fotocamera|Fronte|Retro|Sinistra|Destra|Alto|Adatta|Campo visivo|Luce|Intensità|Esposizione|Riflessi|Ombre|Direzione|Ripristina|Scatta|Trasparente|Cartella|Progetto|Galleria|Schermo intero|Chiudi|Trascina per ruotare · Tasto destro per spostare · Rotella per lo zoom|Su misura',
 pt:'Ambiente|Alpes nevados|Câmara|Frente|Traseira|Esquerda|Direita|Topo|Ajustar|Campo de visão|Luz|Intensidade|Exposição|Reflexos|Sombras|Orientação|Repor|Capturar|Transparente|Pasta|Projeto|Galeria|Ecrã inteiro|Fechar|Arrastar para rodar · Botão direito para mover · Roda para ampliar|Personalizado',
 nl:'Omgeving|Sneeuwalpen|Camera|Voor|Achter|Links|Rechts|Boven|Inpassen|Beeldhoek|Licht|Sterkte|Belichting|Reflecties|Schaduwen|Richting|Herstellen|Vastleggen|Transparant|Map|Project|Galerij|Volledig scherm|Sluiten|Slepen om te draaien · Rechts slepen om te bewegen · Wiel om te zoomen|Aangepast',
 pl:'Otoczenie|Śnieżne Alpy|Aparat|Przód|Tył|Lewy|Prawy|Góra|Dopasuj|Pole widzenia|Światło|Natężenie|Ekspozycja|Odbicia|Cienie|Kierunek|Resetuj|Zrób zdjęcie|Przezroczyste|Folder|Projekt|Galeria|Pełny ekran|Zamknij|Przeciągnij, aby obrócić · Prawy przycisk przesuwa · Kółko przybliża|Własne',
 ja:'背景|雪のアルプス|カメラ|前|後|左|右|上|全体|視野角|照明|強度|露出|反射|影|方向|リセット|撮影|透明|フォルダ|プロジェクト|ギャラリー|全画面|閉じる|ドラッグで回転 · 右ドラッグで移動 · ホイールでズーム|カスタム',
 zh:'环境|雪山|相机|前|后|左|右|顶部|适应|视角|照明|强度|曝光|反射|阴影|方向|重置|拍摄|透明|文件夹|项目|相册|全屏|关闭|拖动旋转 · 右键拖动平移 · 滚轮缩放|自定义'
};
const signLabels={fr:'Enseigne',en:'Sign',de:'Leuchtschild',es:'Letrero',it:'Insegna',pt:'Letreiro',nl:'Lichtreclame',pl:'Szyld',ja:'看板',zh:'灯牌'};
const rotationLabels={
 fr:'Plateau tournant|Lecture|Pause|Sens horaire|Sens antihoraire|Tours/min',
 en:'Turntable|Play|Pause|Clockwise|Counterclockwise|RPM',
 de:'Drehteller|Start|Pause|Im Uhrzeigersinn|Gegen den Uhrzeigersinn|U/min',
 es:'Plataforma giratoria|Reproducir|Pausa|Sentido horario|Sentido antihorario|RPM',
 it:'Pedana rotante|Avvia|Pausa|Orario|Antiorario|Giri/min',
 pt:'Plataforma giratória|Reproduzir|Pausa|Sentido horário|Sentido anti-horário|RPM',
 nl:'Draaiplateau|Afspelen|Pauze|Rechtsom|Linksom|Omw/min',
 pl:'Platforma obrotowa|Odtwórz|Pauza|Zgodnie z ruchem wskazówek|Przeciwnie do ruchu wskazówek|Obr./min',
 ja:'回転台|再生|一時停止|時計回り|反時計回り|回転/分',
 zh:'旋转展台|播放|暂停|顺时针|逆时针|转/分'
};
const style=`
body.photo{--bg:#202021;--tile:#282728;--line:#4d4536;--fg:#f5f0e7;--muted:#c2baad;--accent:#f4c75b;
 --rail:clamp(298px,20vw,354px);--strip:clamp(96px,12vh,142px);background:#0d0e11;color:var(--fg)}
body.photo.sport{--bg:#291317;--tile:#452126;--line:#8a414a;--fg:#f4f2f0;--accent:#ff626d;--muted:#bcbec3}
body.photo.light{--bg:#fff;--tile:#ececee;--line:#adabb0;--fg:#242227;--muted:#524e55;--accent:#a80f22}
body.photo>div:not(#view):not(#room){display:none!important}
.photo #view{display:grid;place-items:center;position:absolute;inset:0 var(--rail) var(--strip) 0;width:auto;height:auto}
.photo #view::after{content:'';position:absolute;inset:0;pointer-events:none;border:solid #070c149c;border-width:var(--matte,0)}
.photo #view canvas{width:100%;height:100%}
.photo.full #view{inset:0}.full #room{display:none}
#room *{box-sizing:border-box;font:inherit;accent-color:var(--accent);scrollbar-width:thin}
#room{font:13px 'Segoe UI',sans-serif;user-select:none}
#room aside,#room footer{position:absolute;background:var(--bg);display:flex}
#room aside{right:0;top:0;bottom:0;width:var(--rail);flex-direction:column;border-left:1px solid var(--line)}
#room header,#room section,#room article{padding:14px 16px}
#room header{border-bottom:1px solid var(--line)}
#room header strong{font-size:17px;font-weight:650}
#room section{overflow-y:auto;flex:1}
#room article{border-top:1px solid var(--line)}
#room footer{left:0;bottom:0;right:var(--rail);height:var(--strip);align-items:center;gap:14px;padding:12px 18px;border-top:1px solid var(--line)}
#room h3{margin:17px 0 9px;font-size:11px;letter-spacing:1.55px;font-weight:700;text-transform:uppercase;color:var(--muted)}
#room h3:first-child{margin-top:0}
#room #path{text-align:left}
#room .row{display:flex;align-items:center;gap:6px}
#room button,#room select,#room input[type=number]{background:var(--tile);border:1px solid var(--line);border-radius:6px;color:inherit;padding:5px 7px;min-width:0}
#room button,#room select{cursor:pointer;min-height:31px;font-weight:550}
#room button:hover,#room button.active,#room select:hover{border-color:var(--accent);color:var(--accent)}
#room button:disabled{opacity:.55;cursor:wait}
#room .grow{flex:1;min-width:0}
#room .cut{display:block;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#room .muted{color:var(--muted);font-size:12px}
#room #places,#room #poses{display:grid;grid-template-columns:repeat(2,1fr);gap:6px}
#room #places button{height:clamp(54px,7vh,83px);color:white;text-shadow:0 1px 3px #000;background-size:cover;background-position:center;display:flex;align-items:end;justify-content:center;border-color:transparent}
#room #places button.active,#room #places button:hover{border-color:var(--accent);box-shadow:0 0 0 1px var(--accent)}
#room #rotation .row button{flex:1}
#room #rotation .row button.dir{font-size:19px;flex:0 0 36px;padding:0}
#room #studio{background-image:linear-gradient(transparent 25%,#08101de6),radial-gradient(ellipse 42% 13% at 50% 49%,#131519 88%,#ffdfa5 93%,#664e36 99%,transparent),linear-gradient(#151a21,#606974 46%,#222730 49%,#353b42)}
#room #poses{grid-template-columns:repeat(4,1fr)}
#room #poses button{font-size:12px;padding:4px 1px}
#room .slider{display:grid;grid-template-columns:minmax(83px,auto) 1fr 60px;align-items:center;gap:6px;margin-top:8px}
#room input{width:100%;margin:0;min-width:0}
#room input[type=number]{text-align:right;padding:4px;font-variant-numeric:tabular-nums}
#room input[type=checkbox]{width:auto;margin-right:5px}
#room #shoot{margin-top:12px;width:100%;padding:11px;background:var(--accent);color:var(--bg);font-size:16px;border:0;font-weight:700}
.sport #room #shoot{background:#cc001d;color:white}.sport #room #shoot:hover{background:#ae001a}
#room #shots{height:100%;display:flex;gap:9px;overflow-x:auto}
#room #shots button{padding:0;height:100%;flex:none;overflow:hidden}
#room #shots img{height:100%;display:block}
#room #large{position:fixed;inset:0;background:#0a0c11ef;width:100%;height:100%;object-fit:contain;cursor:zoom-out;z-index:10}
#room #note{position:absolute;left:16px;bottom:calc(var(--strip) + 12px);max-width:calc(100vw - var(--rail) - 30px);background:#0a0e14ba;color:white;padding:6px 12px;border-radius:20px;pointer-events:none}
#room #note:empty{display:none}
@media(max-height:850px){#room header,#room article,#room section{padding:8px 12px}#room h3{margin:10px 0 5px}#room .slider{margin-top:4px}}
`;
export function panel(q,s,actions){
 const t=(labels[q.lang]||labels.en).split('|');
 const rot=(rotationLabels[q.lang]||rotationLabels.en).split('|');
 const studioName='Studio Premium';
 const root=document.createElement('div');root.id='room';
 document.body.classList.add('photo',q.theme);
 root.innerHTML=`<style>${style}</style>
 <aside><header><div class="row"><strong class="grow">Showroom</strong><button id="full" title="${t[22]} · F11">⛶</button><button id="close" title="${t[23]} · Esc">✕</button></div>
 <div id="model" class="cut muted"></div></header>
 <section><h3>${t[0]}</h3><div id="places"></div>
 <div id="rotation"><label class="row" style="margin-top:10px"><input type="checkbox" id="sign"> ${signLabels[q.lang]||signLabels.en} OpenDarkLivery</label><h3>${rot[0]}</h3>
   <div class="row"><button id="play">▶ ${rot[1]}</button><button id="pause">Ⅱ ${rot[2]}</button>
     <button class="dir" id="clockwise" title="${rot[3]}" aria-label="${rot[3]}">↻</button>
     <button class="dir" id="counter" title="${rot[4]}" aria-label="${rot[4]}">↺</button></div>
 </div><h3>${t[2]}</h3><div id="poses"></div>
 <div id="lens"></div><h3 class="row"><span class="grow">${t[10]}</span><button id="reset">↺ ${t[16]}</button></h3><div id="lights"></div></section>
 <article><div class="row"><select class="grow" id="size"><option value="1920">Full HD · 1920 × 1080</option><option value="2560">QHD · 2560 × 1440</option><option value="3840">4K · 3840 × 2160</option><option value="3440">3440 × 1440</option><option value="0">${t[25]}</option></select>
 <select id="format"><option value="png">PNG</option><option value="jpeg">JPEG</option></select></div>
 <div id="custom" hidden><div class="row" style="margin-top:7px"><input id="width" type="number" min="64" max="8192">×<input id="height" type="number" min="64" max="8192">px</div></div>
 <div class="row" style="margin:9px 0"><label class="grow"><input type="checkbox" id="alpha">${t[18]}</label><button id="project">${t[20]}</button><button id="folder">${t[19]}…</button></div>
 <div id="path" dir="rtl" class="cut muted"></div>
 <button id="shoot">◉　${t[17]}</button></article></aside>
 <footer><div><h3>${t[21]}</h3><div class="muted" id="count"></div></div><div id="shots"></div></footer>
 <span id="note"></span><img id="large" hidden>`;
 document.body.append(root);
 const el=id=>root.querySelector('#'+id);
 function text(id,value){el(id).textContent=el(id).title=value}
 text('model',q.label);text('path',q.folder);
 let timer;
 function note(value){text('note',value);clearTimeout(timer);timer=setTimeout(()=>text('note',''),4800)}
 note(q.warning||t[24]);
 const buttons={};
 for(const [key,name] of Object.entries({studio:studioName,alpine:t[1],paris:'Paris',barfleur:'Barfleur'})){
   const b=buttons[key]=document.createElement('button');b.textContent=name;b.id=key;
   if(key!=='studio')b.style.backgroundImage='linear-gradient(transparent 25%,#08101de6),url(./'+key+'.jpg)';
   b.onclick=()=>{s.place=key;sync();actions.change('place')};el('places').append(b);
 }
 for(const [key,name] of Object.entries({face:t[3],dos:t[4],gauche:t[5],flanc:t[6],avant:'¾ '+t[3],arriere:'¾ '+t[4],dessus:t[7],fit:t[8]})){
   const b=document.createElement('button');b.textContent=name;b.id=key;
   b.onclick=()=>key==='fit'?actions.fit():actions.pose(key);el('poses').append(b);
 }
 for(const [id,key,value] of [['play','playing',true],['pause','playing',false],['clockwise','reverse',false],['counter','reverse',true]]){
   el(id).onclick=()=>{s[key]=value;syncRotation();actions.change(key)};
 }
 el('sign').onchange=()=>{s.sign=el('sign').checked;actions.change('sign')};
 function syncRotation(){
   el('sign').checked=s.sign;
   el('rotation').hidden=s.place!=='studio';
   for(const [id,value] of Object.entries({play:s.playing,pause:!s.playing,clockwise:!s.reverse,counter:s.reverse})){
     el(id).classList.toggle('active',value);el(id).setAttribute('aria-pressed',String(value));
   }
 }
 const sliders={};
 t.push(rot[5]);
 for(const [key,i,min,max,step] of [['rpm',26,.1,6,.1],['fov',9,15,85,1],['light',11,0,200,1],['ev',12,-3,3,.1],['reflection',13,0,100,1],['shadow',14,0,100,1],['angle',15,-180,180,1]]){
   const row=document.createElement('div');row.className='slider';
   row.innerHTML=`<span>${t[i]}${key==='fov'||key==='angle'?' °':''}</span><input type="range"><input type="number">`;
   sliders[key]=row.querySelectorAll('input');
   for(const input of sliders[key]){
     Object.assign(input,{min,max,step,title:t[i]});
     input[input.type==='range'?'oninput':'onchange']=()=>{
       s[key]=Math.max(min,Math.min(max,+input.value));
       for(const item of sliders[key])item.value=s[key];
       actions.change(key);
     };
   }
   el(key==='rpm'?'rotation':key==='fov'?'lens':'lights').append(row);
 }
 const heights={1920:1080,2560:1440,3840:2160,3440:1440};
 function sync(){
   syncRotation();
   for(const key in buttons)buttons[key].classList.toggle('active',key===s.place);
   for(const key in sliders)for(const item of sliders[key])item.value=s[key];
   el('format').value=s.format;el('alpha').checked=s.alpha&&s.format==='png';el('alpha').disabled=s.format!=='png';
   el('size').value=heights[s.width]===s.height?s.width:0;
   el('custom').hidden=el('size').value!=='0';
   el('width').value=s.width;el('height').value=s.height;
 }
 el('size').onchange=()=>{
   const w=+el('size').value;
   if(!w){el('custom').hidden=false;return}
   s.width=w;s.height=heights[w];sync();actions.change('width');
 };
 for(const key of ['width','height'])el(key).onchange=()=>{
   s[key]=Math.max(64,Math.min(8192,Math.round(+el(key).value)));el(key).value=s[key];actions.change(key);
 };
 el('format').onchange=()=>{s.format=el('format').value;sync();actions.change('format')};
 el('alpha').onchange=()=>{s.alpha=el('alpha').checked;actions.change('alpha')};
 el('reset').onclick=actions.reset;el('shoot').onclick=actions.capture;
 el('project').onclick=()=>actions.send('photoFolder',{reset:true});
 el('folder').onclick=()=>actions.send('photoFolder',{reset:false});
 const full=()=>actions.send('photoFull',{full:document.body.classList.toggle('full')});
 el('full').onclick=full;el('close').onclick=()=>actions.send('photoExit');
 el('large').onclick=()=>{el('large').hidden=true;el('large').removeAttribute('src')};
 function keydown(e){
   if(e.key==='F11'||e.key==='Escape'){
     e.preventDefault();
     if(!el('large').hidden)el('large').click();
     else if(e.key==='F11'||document.body.classList.contains('full'))full();
     else el('close').click();
   }
 }
 addEventListener('keydown',keydown);
 sync();text('count','0');
 function busy(value){el('shoot').disabled=value}
 function message(m){
   if(m.op==='photoFolder'){text('path',m.folder);el('shots').replaceChildren();text('count','0')}
   if(m.op==='photoSaved'||m.op==='photoThumb'){
     const b=document.createElement('button'),img=new Image();img.src='data:image/png;base64,'+m.thumb;
     b.append(img);b.title=m.name;b.onclick=()=>actions.send('photoView',{name:m.name});
     const shots=el('shots');
     if(m.op==='photoSaved'){shots.prepend(b);note(m.name);busy(false)}else shots.append(b);
     if(shots.childElementCount>24)shots.lastChild.remove();
     text('count',String(shots.childElementCount));
   }
   if(m.op==='photoError'){note(m.message);busy(false)}
   if(m.op==='photoImage'){
     el('large').src='data:image/'+(m.name.endsWith('png')?'png':'jpeg')+';base64,'+m.data;
     el('large').hidden=false;
   }
 }
 return {sync,message,busy,error:note,dispose(){
   clearTimeout(timer);removeEventListener('keydown',keydown);document.body.classList.remove('photo',q.theme,'full');root.remove();
 }};
}
