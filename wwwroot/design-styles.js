// Design styles page: saved image styles ("trained prompts") per brand. Each style has theme designs and reference images
// (uploaded to the brand) plus written style rules; Premium creative, "New image" and Autopilot draw images in a style.
// Loaded before app.js; uses its helpers at run time.
const DS_LAYOUTS={overlay:['AI artwork + Studio text','The AI paints artwork in this style; Studio sets the headline, logo and website as clean, correctly spelled text.'],full:['AI draws the whole post','The AI draws the whole post in the look of the theme designs, headline included, with a new scene each time. Check the spelling in each image.']};
function dsBrand(){return state.dsBrand||state.brand||state.brands[0]?.id;}
function stylesPage(){
  return heading('Same look, every post.','Teach the image AI your designs once. Every premium image, including Autopilot\'s, then follows the style you pick.',admin()?button('<i class="i i-plus"></i> New design style','ds-new','','primary'):'')+
  `<section class="panel ds-master"><div class="panel-head wrap"><div><h2>Master prompt</h2><p class="hint" style="margin:4px 0 0">The brand's art direction. Added to every premium image of this brand, including Autopilot's, with or without a design style.</p></div><select id="ds-brand" aria-label="Brand">${brandOptions(dsBrand())}</select></div><div id="ds-master-body"><p class="hint"><span class="spinner small"></span> Loading…</p></div></section>
  <section class="panel"><div class="panel-head wrap"><h2>Design styles</h2><span class="hint">Optional looks with your own theme designs and reference images</span></div><div id="ds-body"><p class="hint"><span class="spinner small"></span> Loading styles…</p></div></section>
  <section class="panel ds-how"><h2>How it works</h2><ol><li><strong>Upload theme designs:</strong> 2–5 finished posts that show the look you want (layout, colours, graphics).</li><li><strong>Add reference images</strong> (optional): products, people, textures or objects the images may use.</li><li>Press <strong><i class="i i-sparkles"></i> Describe from images</strong> so the AI writes the style rules, then adjust them.</li><li><strong>Test</strong> the style, then tick it under <strong>Settings → Autopilot</strong> so every daily post uses it.</li></ol><p class="hint">This is not model training: OpenAI does not offer training for image models. Studio sends your saved images and rules with every image request, which keeps posts in the same series. Images with references cost a little more than plain ones.</p></section>`;
}
async function loadStyles(){
  const id=Number(dsBrand());if(!id)return;state.dsBrand=id;
  api(`/brands/${id}/design-master`).then(m=>{if($('#ds-master-body')&&Number($('#ds-brand').value)===id)$('#ds-master-body').innerHTML=dsMaster(m);}).catch(e=>{if($('#ds-master-body'))$('#ds-master-body').innerHTML=`<div class="notice warning">${esc(e.message)}</div>`;});
  try{const list=await api(`/brands/${id}/design-styles`);state.dsList=list;(state.dsCache||={})[id]=list;if($('#ds-body')&&Number($('#ds-brand').value)===id)$('#ds-body').innerHTML=stylesGrid(list);}
  catch(e){if($('#ds-body'))$('#ds-body').innerHTML=`<div class="notice warning">${esc(e.message)}</div>`;}
}
const dsImg=(id,cls='ds-thumb')=>`<img class="${cls}" src="/api/assets/${esc(id)}" alt="" loading="lazy">`;
const DS_MASTER_HINT='e.g. Premium B2B SaaS look. Palette: primary purple #6F4DC3, lavender #B182F3, white. Bright, airy scenes with realistic photography of real people at work, blended with clean glass UI cards. Bold black sans-serif headlines with one word in purple. Logo top-left. Plenty of white space. Every post gets its own scene.';
function dsMaster(m){
  const on=!!m.prompt,when=m.updatedAt&&!m.updatedAt.startsWith('0001')?` · saved ${date(m.updatedAt)}`:'';
  if(!admin())return on?`<p class="ds-prompt" style="-webkit-line-clamp:8">${esc(m.prompt)}</p>`:'<p class="hint">No master prompt yet. An administrator can add one.</p>';
  return `<form id="ds-master-form">${area('Master visual prompt <small>Colours, typography, layout, people, mood, quality</small>','ds-m-prompt',m.prompt,`rows="12" maxlength="10000" placeholder="${esc(DS_MASTER_HINT)}"`)}${area('Never <small>Looks the brand does not want</small>','ds-m-avoid',m.avoid,'rows="3" maxlength="3000" placeholder="e.g. Hacker or cyber themes, dark neon scenes, robots, blue sci-fi, clutter, tiny text, fake-looking AI faces."')}<div class="field-grid">${field('Phone on designs <small>Footer of AI-designed posts</small>','ds-m-phone',m.phone||'','tel','maxlength="30" placeholder="+91 70655 80655"')}${field('Email on designs <small>Shown with the brand website</small>','ds-m-email',m.email||'','email','maxlength="100" placeholder="support@zapim.com"')}</div><div class="row between wrap"><span class="hint">${on?'<span class="status Approved">In use</span>':'<span class="status">Not set</span>'} <span id="ds-m-count">${(m.prompt||'').length.toLocaleString()}</span> / 10,000 characters${when}</span><button class="btn primary" type="submit">Save master prompt</button></div></form>`;
}
function stylesGrid(list){
  if(!list.length)return `<div class="ds-empty"><p><strong>No design styles for ${esc(byBrand(dsBrand())?.name)} yet.</strong></p><p class="hint">Without a style, images follow the master prompt above and the image style chosen under Settings → Autopilot.</p>${admin()?button('<i class="i i-plus"></i> New design style','ds-new','','primary'):''}</div>`;
  return `<div class="ds-grid">${list.map(s=>{const imgs=[...s.themeAssetIds,...s.referenceAssetIds];return `<article class="ds-card"><div class="ds-cover">${imgs.slice(0,3).map(i=>dsImg(i)).join('')||'<span class="ds-noimg">Text rules only</span>'}</div><div class="ds-info"><div class="row between"><h3>${esc(s.name)}</h3>${s.autopilot?'<span class="ap-chip"><i class="i i-sparkles"></i> Autopilot</span>':''}</div><p class="hint">${esc(DS_LAYOUTS[s.layout]?.[0]||s.layout)} · ${s.themeAssetIds.length} theme design${s.themeAssetIds.length===1?'':'s'} · ${s.referenceAssetIds.length} reference${s.referenceAssetIds.length===1?'':'s'}</p><p class="ds-prompt">${esc(s.prompt||'No written rules yet.')}</p><div class="row wrap">${state.session.aiEnabled?button('<i class="i i-sparkles"></i> Test','ds-test',`data-style="${esc(s.id)}"`,'small primary'):''}${admin()?button('Edit','ds-edit',`data-style="${esc(s.id)}"`,'small'):''}</div></div></article>`;}).join('')}</div>`;
}
function dsEditor(){
  const s=state.dsEdit,imgs=(key,label,hint,input)=>`<div class="field"><label>${label} <small>${hint}</small></label><div class="ds-images">${s[key].map(i=>`<span class="ds-image">${dsImg(i)}<button type="button" class="ds-remove" data-action="ds-remove" data-key="${key}" data-asset="${esc(i)}" aria-label="Remove image">×</button></span>`).join('')}<label class="ds-add" for="${input}"><span><i class="i i-plus"></i></span>Upload</label><input type="file" id="${input}" data-key="${key}" accept="image/jpeg,image/png" multiple hidden></div></div>`;
  const total=s.themeAssetIds.length+s.referenceAssetIds.length;
  return `<form id="ds-form"><div class="field-grid">${field('Style name','ds-name',s.name,'text','maxlength="60" placeholder="e.g. Blue 3D product series" required')}<div class="field"><label>Brand</label><input value="${esc(byBrand(s.brandId)?.name)}" disabled></div></div>
  <div class="field"><label>How text gets onto the image</label>${Object.entries(DS_LAYOUTS).map(([k,[t,d]])=>`<label class="check ds-layout"><input type="radio" name="ds-layout" value="${k}" ${s.layout===k?'checked':''}> <span><strong>${t}</strong><br><small class="hint">${d}</small></span></label>`).join('')}</div>
  ${imgs('themeAssetIds','Theme designs','Finished posts to copy the look of','ds-up-theme')}
  ${imgs('referenceAssetIds','Reference images','Optional: products, objects, textures or mood to use','ds-up-ref')}
  <p class="hint">${total} of 8 images. JPEG or PNG, up to 5 MB each.</p>
  <div class="row wrap">${state.session.aiEnabled?button('<i class="i i-sparkles"></i> Describe from images','ds-describe','','small'):''}<span class="hint">The AI looks at the images and writes the rules below. You can edit them.</span></div>
  ${area('Style rules <small>What every image must look like</small>','ds-prompt',s.prompt,'rows="7" maxlength="3000" placeholder="e.g. Deep navy background with soft blue glow. Glossy 3D objects floating at centre. Headline bottom-left in bold white sans-serif. Logo top-left on a white chip. Violet-pink accent line under the headline."')}
  ${area('Never <small>Things that break the look</small>','ds-avoid',s.avoid,'rows="2" maxlength="1000" placeholder="e.g. No stock-photo people, no busy backgrounds, no red."')}
  <label class="check"><input type="checkbox" id="ds-logo" ${s.logo?'checked':''}> Put the brand logo on images <small class="hint">(uploaded under Brands)</small></label>
  <div class="studio-actions"><button class="btn primary" type="submit">Save style</button>${s.id?button('Delete','ds-delete','','ghost small'):''}</div></form>`;
}
function dsRead(){const s=state.dsEdit;if(!$('#ds-form'))return s;Object.assign(s,{name:$('#ds-name').value,layout:document.querySelector('input[name="ds-layout"]:checked')?.value||'overlay',prompt:$('#ds-prompt').value,avoid:$('#ds-avoid').value,logo:$('#ds-logo').checked});return s;}
function dsOpen(style){
  state.dsEdit=style?{...style,themeAssetIds:[...style.themeAssetIds],referenceAssetIds:[...style.referenceAssetIds]}:{id:'',brandId:Number(dsBrand()),name:'',layout:'overlay',prompt:'',avoid:'',themeAssetIds:[],referenceAssetIds:[],logo:true};
  modal(style?`Edit “${esc(style.name)}”`:'New design style',dsEditor());$('#modal').classList.add('wide');
}
// Callers read the form (dsRead) before changing state.dsEdit, so the redraw keeps both.
function dsRedraw(){$('#modal-content').querySelector('#ds-form').outerHTML=dsEditor();}
function dsTest(style){
  modal(`Test “${esc(style.name)}”`,`<form id="ds-test-form" data-style="${esc(style.id)}">${field('Headline on the image','ds-t-headline','Talk to customers where they already are','text','maxlength="110" required')}${field('Eyebrow','ds-t-kicker','WHATSAPP BUSINESS','text','maxlength="50"')}${area('Idea for the picture','ds-t-brief','A shopper chatting with a brand on WhatsApp, order updates appearing as glowing message bubbles','rows="2" maxlength="2000"')}<p class="hint">Makes one premium image (≈ $${(state.autopilot?.imageCost||0.17).toFixed(2)}, counted in the monthly image budget). It is saved to the brand's assets.</p><div class="studio-actions"><button class="btn primary" type="submit"><i class="i i-sparkles"></i> Make test image</button></div><div id="ds-t-result"></div></form>`);$('#modal').classList.add('wide');
}
// Lets someone choose a design style for one image. Resolves to a style id, '' for the general look, or null when closed.
async function pickStyle(brandId,title,current=''){
  let list=state.dsCache?.[brandId];if(!list){try{list=await api(`/brands/${brandId}/design-styles`);(state.dsCache||={})[brandId]=list;}catch{list=[];}}
  if(!list.length)return '';
  return new Promise(resolve=>{
    state.dsResolve=resolve;
    modal(title,`<p class="hint">Choose the look for this image.</p><div class="ds-pick">${list.map(s=>`<button class="ds-pick-card ${s.id===current?'current':''}" data-action="ds-pick" data-style="${esc(s.id)}"><span class="ds-cover small">${[...s.themeAssetIds,...s.referenceAssetIds].slice(0,2).map(i=>dsImg(i)).join('')||'<span class="ds-noimg">Rules only</span>'}</span><strong>${esc(s.name)}</strong>${s.id===current?'<small>Used last time</small>':s.autopilot?'<small>Autopilot style</small>':''}</button>`).join('')}<button class="ds-pick-card" data-action="ds-pick" data-style=""><span class="ds-cover small"><span class="ds-noimg">General look</span></span><strong>No style</strong><small>Settings → Autopilot look</small></button></div>`);
    $('#modal').classList.add('wide');
  });
}
document.addEventListener('close',e=>{if(e.target.id==='modal'&&state.dsResolve){const r=state.dsResolve;state.dsResolve=null;r(null);}},true);

document.addEventListener('click',async e=>{
  const el=e.target.closest('[data-action]');if(!el)return;const action=el.dataset.action;
  // Premium creative and "New image" ask for a style first when the brand has any.
  if((action==='premium-image'||(action==='regen'&&el.dataset.part==='image'))&&!el.dataset.styled){
    e.preventDefault();e.stopImmediatePropagation();
    const p=action==='regen'?state.posts.find(x=>x.id===Number(el.dataset.id)):null,brandId=p?p.brandId:readDraft().brandId;
    const style=await pickStyle(brandId,action==='regen'?'New image':'Premium creative',p?.styleId||'');if(style===null)return;
    if(action==='regen'){state.regenStyle=style||'none';if($('#modal').open)$('#modal').close();detail(p.id);const again=document.querySelector(`[data-action="regen"][data-id="${p.id}"][data-part="image"]`);if(again){again.dataset.styled='1';again.click();}return;}
    state.creativeStyle=style;$('#modal').open&&$('#modal').close();el.dataset.styled='1';el.click();delete el.dataset.styled;return;
  }
  if(!action.startsWith('ds-'))return;e.preventDefault();e.stopImmediatePropagation();
  if(action==='ds-pick'){const r=state.dsResolve;state.dsResolve=null;r?.(el.dataset.style);return;}
  if(action==='ds-new'){dsOpen(null);return;}
  if(action==='ds-edit'){dsOpen(state.dsList.find(s=>s.id===el.dataset.style));return;}
  if(action==='ds-test'){dsTest(state.dsList.find(s=>s.id===el.dataset.style));return;}
  if(action==='ds-remove'){dsRead();state.dsEdit[el.dataset.key]=state.dsEdit[el.dataset.key].filter(i=>i!==el.dataset.asset);dsRedraw();return;}
  el.disabled=true;const old=el.innerHTML;
  try{
    if(action==='ds-describe'){const s=dsRead();if(!s.themeAssetIds.length&&!s.referenceAssetIds.length)throw Error('Upload a theme design or reference image first.');el.textContent='Looking at the images…';const r=await api(`/brands/${s.brandId}/design-styles/describe`,{method:'POST',body:{themeAssetIds:s.themeAssetIds,referenceAssetIds:s.referenceAssetIds}});s.prompt=r.style;s.avoid=r.avoid||s.avoid;dsRedraw();toast('Style rules written. Read them and adjust anything that is off.');}
    if(action==='ds-delete'){const s=state.dsEdit;if(!confirm(`Delete the style “${s.name}”? Its images stay in the brand's assets.`))return;await api(`/brands/${s.brandId}/design-styles/${s.id}`,{method:'DELETE'});$('#modal').close();toast('Style deleted.');loadStyles();}
  }catch(err){toast(err.message,true);}finally{if(el.isConnected){el.disabled=false;el.innerHTML=old;}}
},true);
document.addEventListener('change',async e=>{
  if(e.target.id==='ds-brand'){state.dsBrand=Number(e.target.value);$('#ds-body').innerHTML='<p class="hint"><span class="spinner small"></span> Loading styles…</p>';$('#ds-master-body').innerHTML='<p class="hint"><span class="spinner small"></span> Loading…</p>';loadStyles();return;}
  if(!['ds-up-theme','ds-up-ref'].includes(e.target.id))return;
  const s=dsRead(),key=e.target.dataset.key,files=[...e.target.files];
  const room=8-s.themeAssetIds.length-s.referenceAssetIds.length;if(files.length>room){toast(`A style can hold 8 images. ${room>0?`Choose up to ${room} more.`:'Remove one first.'}`,true);return;}
  toast(`Uploading ${files.length} image${files.length===1?'':'s'}…`);
  try{for(const f of files){if(!/^image\/(jpeg|png)$/.test(f.type))throw Error(`${f.name}: use a JPEG or PNG image.`);if(f.size>5e6)throw Error(`${f.name} is over 5 MB.`);const form=new FormData();form.append('file',f,f.name);const a=await api(`/brands/${s.brandId}/assets`,{method:'POST',body:form});s[key].push(a.id);}toast('Uploaded.');}
  catch(err){toast(err.message,true);}
  dsRedraw();
});
document.addEventListener('submit',async e=>{
  if(e.target.id==='ds-form'){e.preventDefault();e.stopImmediatePropagation();const s=dsRead(),btn=e.target.querySelector('button[type=submit]');btn.disabled=true;
    try{const body={name:s.name,layout:s.layout,prompt:s.prompt,avoid:s.avoid,themeAssetIds:s.themeAssetIds,referenceAssetIds:s.referenceAssetIds,logo:s.logo};await api(`/brands/${s.brandId}/design-styles${s.id?'/'+s.id:''}`,{method:s.id?'PUT':'POST',body});$('#modal').close();toast(s.id?'Style saved.':'Style created. Press Test to try it.');state.dsBrand=s.brandId;if($('#ds-brand'))$('#ds-brand').value=s.brandId;loadStyles();}
    catch(err){toast(err.message,true);}finally{if(btn.isConnected)btn.disabled=false;}}
  if(e.target.id==='ds-master-form'){e.preventDefault();e.stopImmediatePropagation();const id=Number(dsBrand()),btn=e.target.querySelector('button[type=submit]');btn.disabled=true;
    try{const m=await api(`/brands/${id}/design-master`,{method:'PUT',body:{prompt:$('#ds-m-prompt').value,avoid:$('#ds-m-avoid').value,phone:$('#ds-m-phone').value,email:$('#ds-m-email').value}});$('#ds-master-body').innerHTML=dsMaster(m);toast(m.prompt||m.phone||m.email?`Master prompt saved. Every new premium image for ${byBrand(id)?.name} follows it.`:'Master prompt removed.');}
    catch(err){toast(err.message,true);}finally{if(btn.isConnected)btn.disabled=false;}return;}
  if(e.target.id==='ds-test-form'){e.preventDefault();e.stopImmediatePropagation();const btn=e.target.querySelector('button[type=submit]'),style=state.dsList.find(s=>s.id===e.target.dataset.style);btn.disabled=true;btn.textContent='Drawing… (up to a minute)';
    try{const a=await api(`/brands/${style.brandId}/creative`,{method:'POST',body:{headline:$('#ds-t-headline').value,kicker:$('#ds-t-kicker').value,brief:$('#ds-t-brief').value,styleId:style.id}});$('#ds-t-result').innerHTML=`<img class="ds-result" src="/api/assets/${esc(a.id)}" alt="Test image in the ${esc(style.name)} style"><p class="hint">Not quite right? Adjust the style rules or images under Edit and test again.</p>`;}
    catch(err){toast(err.message,true);}finally{if(btn.isConnected){btn.disabled=false;btn.innerHTML='<i class="i i-sparkles"></i> Make another';}}}
},true);
document.addEventListener('input',e=>{if(e.target.id==='ds-m-prompt'&&$('#ds-m-count'))$('#ds-m-count').textContent=e.target.value.length.toLocaleString();});
