'use strict';
// Autopilot, posts that go to several networks at once, realistic network previews, delivery status and Metricool analytics.
// Loaded before app.js; it uses app.js helpers ($, esc, api, button, modal, platform...) when its functions run.

const nets=p=>String(p?.platform||'').split(',').map(s=>s.trim()).filter(Boolean);
const netIcons=p=>nets(p).map(n=>platform(n)).join(' ');
const netNames=p=>nets(p).map(n=>platformName(n)).join(', ');
const NET_LIMITS={Instagram:2200,LinkedIn:3000,Google:1500,Facebook:63206};
const captionLimit=list=>{const l=list.filter(n=>n!=='Google'||list.length===1).map(n=>NET_LIMITS[n]||5000);return l.length?Math.min(...l):1500;};
const handle=b=>String(b?.name||'brand').toLowerCase().replace(/[^a-z0-9]+/g,'');

// The caption as each network receives it (the server applies the same rules when sending).
function networkCaption(caption,network){
  let t=String(caption||'').trim();
  if(network==='Google')t=t.replace(/(^|\s)#[\p{L}\p{N}_]+/gu,'$1').replace(/[ \t]+\n/g,'\n').replace(/\n{3,}/g,'\n\n').trim();
  if(network==='Instagram'&&/https?:\/\/\S+/.test(t)){t=t.replace(/[ \t]*https?:\/\/\S+/g,'').replace(/\n{3,}/g,'\n\n').trim();if(!/link in (our )?bio/i.test(t))t+='\n\nLink in bio.';}
  const limit=NET_LIMITS[network]||5000;
  if(t.length>limit){const cut=t.slice(0,limit-1),s=cut.lastIndexOf(' ');t=(s>limit/2?cut.slice(0,s):cut).trimEnd()+'…';}
  return t;
}
const richText=s=>esc(s).replace(/(^|\s)(#[\p{L}\p{N}_]+)/gu,'$1<span class="pv-tag">$2</span>').replace(/(https?:\/\/[^\s<]+)/g,'<span class="pv-link">$1</span>');

// One realistic preview per network: layout, clamped caption with "more", image crop and action bar as each network shows them.
function previewCard(network,p,b){
  const cap=networkCaption(p.caption,network),pdf=isPdf(p),img=p.assetId&&!pdf?`<img class="pv-img" src="/api/assets/${esc(p.assetId)}" alt="">`:pdf?'<div class="pv-img pv-pdf">PDF carousel · swipe ›</div>':'';
  const av=avatar(b,'pv-avatar'),name=esc(b?.name||'Brand'),text=`<div class="pv-text" data-action="pv-more">${richText(cap)}</div>`;
  const when=p.scheduledAt&&p.status!=='Published'?date(p.scheduledAt,{weekday:'short',day:'numeric',month:'short',hour:'2-digit',minute:'2-digit'}):'Just now';
  if(network==='Instagram')return `<article class="pv pv-ig"><div class="pv-label">${platform('Instagram')} Instagram</div><header>${av}<strong>${esc(handle(b))}</strong><span class="pv-dots">•••</span></header>${img||'<div class="pv-img pv-missing">Instagram needs an image</div>'}<div class="pv-bar"><span>♡</span><span>◯</span><span>➤</span><span class="pv-save">⌑</span></div><div class="pv-ig-text"><strong>${esc(handle(b))}</strong> ${text}</div><small class="pv-when">${esc(when)}</small></article>`;
  if(network==='LinkedIn')return `<article class="pv pv-li"><div class="pv-label">${platform('LinkedIn')} LinkedIn</div><header>${av}<div><strong>${name}</strong><small>Followers · ${esc(when)} · 🌐</small></div><span class="pv-dots">•••</span></header>${text}${img}<div class="pv-bar"><span>👍 Like</span><span>💬 Comment</span><span>🔁 Repost</span><span>➤ Send</span></div></article>`;
  if(network==='Facebook')return `<article class="pv pv-fb"><div class="pv-label">${platform('Facebook')} Facebook</div><header>${av}<div><strong>${name}</strong><small>${esc(when)} · 🌎</small></div><span class="pv-dots">•••</span></header>${text}${img}<div class="pv-bar"><span>👍 Like</span><span>💬 Comment</span><span>↗ Share</span></div></article>`;
  return `<article class="pv pv-gb"><div class="pv-label">${platform('Google')} Google Business Profile</div><header>${av}<div><strong>${name}</strong><small>${esc(when)}</small></div></header>${img?img.replace('pv-img','pv-img pv-wide'):''}${text}<div class="pv-cta"><span>Learn more</span></div></article>`;
}
function previews(p){const b=byBrand(p.brandId);return `<div class="pv-grid">${nets(p).map(n=>previewCard(n,p,b)).join('')}</div><p class="hint">Previews show how each network displays the post: Instagram gets “Link in bio” instead of links, Google Business gets the caption without hashtags (up to 1,500 characters). Tap a caption to see all of it.</p>`;}

// What happened on each network after sending.
function deliveryList(p){
  const d=p.deliveries||{},keys=nets(p).filter(n=>d[n]);if(!keys.length)return '';
  const label={sent:'Sent, waiting for the network',live:'Live',failed:'Failed',unknown:'Unknown: check the profile'};
  return `<div class="deliveries">${keys.map(n=>{const x=d[n],cls=x.state==='live'?'Published':x.state==='failed'||x.state==='unknown'?'NeedsAttention':'Scheduled';return `<div class="delivery">${platform(n)}<strong>${esc(platformName(n))}</strong><span class="status ${cls}">${esc(label[x.state]||x.state)}</span>${x.url&&/^https:\/\//.test(x.url)?`<a href="${esc(x.url)}" target="_blank" rel="noopener">View post ↗</a>`:''}${x.error?`<small>${esc(x.error)}</small>`:''}</div>`;}).join('')}</div>`;
}

// The post window, with network previews. Replaces the single-network view.
function detail(id){
  const p=state.posts.find(x=>x.id===id);if(!p)return;const b=byBrand(p.brandId),editable=['Draft','ChangesRequested','InReview','Approved'].includes(p.status);
  let actions='';
  if(['Draft','ChangesRequested'].includes(p.status))actions+=button('Edit','edit',`data-id="${id}"`)+button('Send for review','transition',`data-id="${id}" data-transition="review"`,'primary');
  if(p.status==='InReview'){if(approver())actions+=button('Request changes','request-changes',`data-id="${id}"`)+button(p.autopilot&&state.session.publishingEnabled?'Approve &amp; schedule':'Approve','transition',`data-id="${id}" data-transition="approve"`,'primary');actions+=button('Edit','edit',`data-id="${id}"`);}
  if(p.status==='Approved'&&approver())actions+=button('Schedule','schedule-form',`data-id="${id}"`)+button('Publish now','publish-confirm',`data-id="${id}"`,'primary');
  if(admin()&&['Draft','ChangesRequested','InReview'].includes(p.status))actions+=button('Post now','publish-confirm',`data-id="${id}"`,'small');
  if(p.status==='NeedsAttention'&&approver()&&nets(p).some(n=>p.deliveries?.[n]?.state!=='live'&&p.deliveries?.[n]?.state!=='sent'))actions+=button(Object.keys(p.deliveries||{}).length?'Retry failed networks':'Retry','transition',`data-id="${id}" data-transition="retry"`,'primary');
  if(editable&&(approver()||p.createdBy===state.session.user.id)&&state.session.aiEnabled)actions+=button('✦ New image','regen',`data-id="${id}" data-part="image"`,'small')+(p.autopilot?button('✦ Rewrite post','regen',`data-id="${id}" data-part="all"`,'small'):'');
  if(['Approved','Scheduled','InReview','ChangesRequested'].includes(p.status))actions+=button(p.status==='Scheduled'?'Cancel schedule':'Return to draft','transition',`data-id="${id}" data-transition="draft"`,'small');
  actions+=button('Duplicate','duplicate',`data-id="${id}"`,'small');
  if(!['Scheduled','Publishing'].includes(p.status))actions+=button('Archive','transition',`data-id="${id}" data-transition="archive"`,'ghost small');
  const slot=p.scheduledAt?(p.status==='Scheduled'?`Goes out <strong>${date(p.scheduledAt,{weekday:'short',day:'numeric',month:'short',hour:'2-digit',minute:'2-digit'})}</strong> on ${esc(netNames(p))}, all at once.`:p.status==='Published'?`Published ${date(p.publishedAt||p.scheduledAt)}.`:p.autopilot?`Posting slot: <strong>${date(p.scheduledAt,{weekday:'short',day:'numeric',month:'short',hour:'2-digit',minute:'2-digit'})}</strong> on ${esc(netNames(p))}. ${state.session.publishingEnabled?'Approving schedules it for this time, or for the next free slot if this one has passed.':'Live publishing is off, so approving keeps it Approved; it is booked into its slot once publishing is turned on.'}`:`Suggested time: ${date(p.scheduledAt)}.`):'';
  modal(esc(p.title),`<div class="row between wrap"><span class="row">${netIcons(p)} ${esc(b?.name)} · ${esc(netNames(p))}</span><span class="row">${p.autopilot?'<span class="ap-chip">✦ Autopilot</span>':''}${badge(p.status)}</span></div>${slot?`<p class="slot-line">${slot}</p>`:''}${p.reviewNote?`<div class="notice">${esc(p.reviewNote)}</div>`:''}${p.error?`<div class="notice warning">${esc(p.error)}</div>`:''}${deliveryList(p)}${editable&&approver()?`<div class="net-edit" id="detail-networks" data-id="${id}"><span class="hint">Loading networks…</span></div>`:''}${previews(p)}${isPdf(p)?`<p><a class="btn small" href="/api/assets/${esc(p.assetId)}" target="_blank" rel="noopener">Open the PDF carousel ↗</a></p>`:''}<div class="row wrap" style="margin-top:20px">${actions}</div>`);
  $('#modal').classList.add('wide');
  if(editable&&approver())api(`/brands/${p.brandId}/metricool`).then(m=>{const box=$('#detail-networks');if(!box||Number(box.dataset.id)!==id)return;const connected=m.account&&m.networks?m.networks:PLATFORMS;const options=PLATFORMS.filter(n=>connected.includes(n)||nets(p).includes(n));box.innerHTML=`<span class="hint">Goes to:</span><div class="checklist">${options.map(n=>`<label><input type="checkbox" name="detail-network" value="${n}" ${nets(p).includes(n)?'checked':''}> ${platformName(n)}${connected.includes(n)?'':' <small>(not connected)</small>'}</label>`).join('')}</div>${button('Save networks','save-networks',`data-id="${id}"`,'small')}`;}).catch(()=>{const box=$('#detail-networks');if(box)box.remove();});
}

// Shows the networks and previews before an immediate post.
function postNowConfirm(id){const p=state.posts.find(x=>x.id===id);if(!p)return;modal('Post this now?',`<p>This publishes <strong>${esc(p.title)}</strong> for <strong>${esc(byBrand(p.brandId)?.name)}</strong> right away on ${esc(netNames(p))}${p.status==='Approved'?'':', without the usual review'}.</p>${previews(p)}<div class="row wrap" style="margin-top:18px">${button(`Post now on ${esc(netNames(p))}`,'transition',`data-id="${id}" data-transition="publish"`,'primary')}${button('Cancel','close','','ghost')}</div>`);$('#modal').classList.add('wide');}

function autopilotNote(){const n=visiblePosts().filter(p=>p.autopilot&&p.status==='InReview').length;return n?`<div class="notice ap-note">✦ Autopilot wrote <strong>${n}</strong> post${n===1?'':'s'} waiting for approval. ${state.session.publishingEnabled?'Approving one schedules it for its posting slot on every chosen network.':'Live publishing is off: approved posts are booked into their slots once it is turned on.'}</div>`:'';}

// ---- Autopilot settings (Settings page) ----
function autopilotPanel(){return `<div class="panel ap-panel" id="autopilot-panel"><div class="row between wrap" style="align-items:flex-start"><div><h3>✦ Autopilot</h3><p class="hint" style="max-width:640px">Studio writes posts with premium creatives into each brand's posting slots and sends them for approval. Approving a post books it into its slot, and it then goes to every chosen network at the same time.</p></div><div id="autopilot-state"></div></div><div id="autopilot-body"><p class="hint">Loading Autopilot…</p></div></div>`;}
const apChecks=(name,items,selected,label=x=>x)=>`<div class="checklist">${items.map(x=>`<label><input type="checkbox" name="${name}" value="${esc(x)}" ${selected.includes(x)?'checked':''}> ${esc(label(x))}</label>`).join('')}</div>`;
const apSelect=(id,options,value)=>`<select id="${id}" name="${id}">${(options.some(([v])=>String(v)===String(value))?options:[...options,[value,String(value)]]).map(([v,l])=>`<option value="${esc(v)}" ${String(v)===String(value)?'selected':''}>${esc(l)}</option>`).join('')}</select>`;
function autopilotForm(a){
  const c=a.config,left=Math.max(0,Math.floor((c.monthlyBudget-a.spentThisMonth)/a.imageCost));
  return `${!a.saved?'<div class="notice">These are the answers from your Autopilot form. Check them, press <strong>Save Autopilot</strong>, then <strong>Turn on</strong>.</div>':''}${a.aiConfigured?'':'<div class="notice warning">Add an OpenAI API key below first: Autopilot uses it to write posts and draw creatives.</div>'}
  <div class="ap-status"><div><small>Status</small><strong>${c.paused?'Paused':'On'}</strong></div><div><small>Image spend this month</small><strong>$${a.spentThisMonth.toFixed(2)} <span class="muted">of $${Number(c.monthlyBudget).toFixed(0)}</span></strong><span class="hint">About ${left} more premium image${left===1?'':'s'} (≈ $${a.imageCost.toFixed(2)} each)</span></div><div class="ap-message"><small>Last run</small><span>${a.message?esc(a.message):'Autopilot has not run yet.'}${a.messageAt?`<br><span class="hint">${new Date(a.messageAt).toLocaleString()}</span>`:''}</span>${a.running?.length?'<span class="hint ap-running"><span class="spinner small"></span> Writing posts now…</span>':''}</div></div>
  <form id="autopilot-form">
  <div class="ap-section"><h4>1 · Brands and writing</h4>
    <div class="field"><label>Brands Studio posts for automatically</label>${apChecks('ap-brands',state.brands.map(b=>String(b.id)),c.brandIds.map(String),id=>byBrand(Number(id))?.name)}</div>
    <div class="field-grid"><div class="field"><label for="ap-ahead">Keep posts ready for the next</label>${apSelect('ap-ahead',[[3,'3 days'],[7,'7 days'],[14,'14 days'],[30,'30 days']],c.aheadDays)}</div><div class="field"><label for="ap-writeAt">Write new posts each day at</label><input type="time" id="ap-writeAt" value="${esc(c.writeAt)}"></div></div>
    ${area('Topics to rotate through <small>One per line</small>','ap-themes',c.themes.join('\n'),'rows="6"')}
    <div class="field"><label for="ap-norepeat">Don't repeat a topic within</label>${apSelect('ap-norepeat',[[0,'No limit'],[3,'3 days'],[7,'7 days'],[14,'14 days']],c.noRepeatDays)}</div></div>
  <div class="ap-section"><h4>2 · Posting schedule</h4>
    <div class="field-grid">${field('Posting times <small>One post per time, comma-separated</small>','ap-times',c.times.join(', '),'text','placeholder="10:00, 17:00"')}<div class="field"><label for="ap-tz">Time zone</label>${apSelect('ap-tz',a.zones.map(z=>[z,z==='Asia/Kolkata'?'Asia/Kolkata (IST)':z]),c.timeZone)}</div></div>
    <div class="field"><label>Days</label>${apChecks('ap-days',['Mon','Tue','Wed','Thu','Fri','Sat','Sun'],c.days)}</div>
    ${area('Dates to skip <small>One per line, e.g. 2026-12-25</small>','ap-skip',c.skipDates.join('\n'),'rows="3"')}</div>
  <div class="ap-section"><h4>3 · Creatives</h4>
    <div class="field-grid"><div class="field"><label for="ap-style">Image style</label>${apSelect('ap-style',[['art','AI artwork + headline and logo as clean text (recommended)'],['photo','Realistic AI photo, no text'],['ai','Design drawn fully by AI, text included']],c.imageStyle)}</div><div class="field"><label for="ap-budget">Monthly image budget (USD)</label><input type="number" id="ap-budget" min="0" max="1000" value="${esc(c.monthlyBudget)}"></div></div>
    <div class="field"><label>Design styles <small>Tick styles to use; a brand with several takes them in turn. A brand with none ticked uses the image style above.</small></label>${a.designStyles.length?apChecks('ap-dstyles',a.designStyles.map(s=>s.id),c.designStyleIds||[],id=>{const s=a.designStyles.find(x=>x.id===id);return `${s.name} (${byBrand(s.brandId)?.name||''})`;}):'<p class="hint">No design styles yet. Create them on the <button type="button" class="btn ghost small" data-nav="Design styles">Design styles</button> page.</p>'}</div>
    <label class="check"><input type="checkbox" id="ap-logo" ${c.logo?'checked':''}> Put the brand logo on every image <small class="hint">(upload logos under Brands)</small></label>
    ${area('Look and feel notes','ap-look',c.lookNotes,'rows="2" placeholder="e.g. No people\'s faces. Dark blue backgrounds."')}</div>
  <div class="ap-section"><h4>4 · Captions</h4>
    <div class="field-grid"><div class="field"><label for="ap-hashtags">Hashtags per post</label>${apSelect('ap-hashtags',[0,3,5,8,10].map(n=>[n,String(n)]),c.hashtags)}</div><div class="field"><label for="ap-language">Language</label>${apSelect('ap-language',[['English','English'],['English and Hindi mix','English and Hindi mix'],['Hindi','Hindi']],c.language)}</div></div>
    ${field('Hashtags to always include','ap-tags',c.fixedTags,'text','placeholder="#Zapim #CPaaS" maxlength="200"')}
    ${area('Tone notes','ap-tone',c.toneNotes,'rows="2" placeholder="Professional and friendly, short sentences, a clear call to action."')}</div>
  <div class="ap-section"><h4>5 · Networks</h4>
    <div class="field"><label class="check"><input type="radio" name="ap-mode" value="all" ${c.networkMode==='all'?'checked':''}> Every network connected for the brand in Metricool</label><label class="check"><input type="radio" name="ap-mode" value="chosen" ${c.networkMode==='chosen'?'checked':''}> Only these networks (when connected):</label>${apChecks('ap-networks',PLATFORMS,c.networks,platformName)}</div></div>
  <div class="studio-actions"><button class="btn primary" type="submit">Save Autopilot</button>${button(c.paused?'Turn on':'Pause','autopilot-toggle','',c.paused?'dark':'')}<span class="row ap-run"><select id="ap-run-brand" aria-label="Brand to run now">${brandOptions(c.brandIds[0]||state.brands[0]?.id)}</select>${button('Run now','autopilot-run','','small')}</span></div>
  </form>`;
}
function autopilotValues(){const f=$('#autopilot-form'),all=n=>[...f.querySelectorAll(`input[name="${n}"]:checked`)].map(x=>x.value),lines=id=>$(id).value.split('\n').map(s=>s.trim()).filter(Boolean);return {brandIds:all('ap-brands').map(Number),paused:state.autopilot.config.paused,aheadDays:Number($('#ap-ahead').value),writeAt:$('#ap-writeAt').value,themes:lines('#ap-themes'),noRepeatDays:Number($('#ap-norepeat').value),times:$('#ap-times').value.split(',').map(s=>s.trim()).filter(Boolean),days:all('ap-days'),timeZone:$('#ap-tz').value,skipDates:lines('#ap-skip'),imageStyle:$('#ap-style').value,logo:$('#ap-logo').checked,monthlyBudget:Number($('#ap-budget').value||0),lookNotes:$('#ap-look').value,hashtags:Number($('#ap-hashtags').value),fixedTags:$('#ap-tags').value,language:$('#ap-language').value,toneNotes:$('#ap-tone').value,networkMode:f.querySelector('input[name="ap-mode"]:checked')?.value||'all',networks:all('ap-networks'),designStyleIds:all('ap-dstyles')};}
function showAutopilot(a){state.autopilot=a;if(!$('#autopilot-body'))return;$('#autopilot-body').innerHTML=autopilotForm(a);$('#autopilot-state').innerHTML=`<span class="status ${a.config.paused?'':'Published'}">${a.config.paused?'Paused':'Autopilot on'}</span>`;}
async function loadAutopilot(){try{const a=await api('/autopilot');showAutopilot(a);if(a.running?.length)watchAutopilot();}catch(e){if($('#autopilot-body'))$('#autopilot-body').innerHTML=`<div class="notice warning">${esc(e.message)}</div>`;}}
// While a run is going, check every 10 seconds (up to 15 minutes) and refresh the posts when it finishes.
function watchAutopilot(){clearTimeout(state.apTimer);let n=0;const tick=async()=>{if(++n>90||!$('#autopilot-body'))return;try{const a=await api('/autopilot');const was=state.autopilot?.messageAt;if(!a.running.length){if(a.messageAt!==was||n>1){await refresh();showAutopilot(a);toast(a.message||'Autopilot finished.');return;}}else if($('#autopilot-body')&&!$('#autopilot-form')?.matches(':focus-within'))showAutopilot(a);}catch{}state.apTimer=setTimeout(tick,10000);};state.apTimer=setTimeout(tick,10000);}

// ---- Analytics from Metricool (Reports page) ----
const METRIC_ORDER=['impressions','impressionCount','reach','views','videoviews','interactions','engagement','likes','reactions','comments','shares','saves','saved','clicks','clickCount'];
const metricName=k=>k.replace(/([a-z])([A-Z])/g,'$1 $2').replace(/_/g,' ').replace(/^./,c=>c.toUpperCase());
const fmt=n=>n==null?'–':Math.abs(n)>=1e6?(n/1e6).toFixed(1)+'M':Math.abs(n)>=1e4?(n/1e3).toFixed(1)+'k':Number.isInteger(n)?n.toLocaleString():(Math.round(n*100)/100).toLocaleString();
function spark(points){const v=(points||[]).filter(x=>typeof x==='number');if(v.length<2)return '';const min=Math.min(...v),max=Math.max(...v),r=max-min||1;const pts=v.map((x,i)=>`${(i/(v.length-1)*116+2).toFixed(1)},${(30-(x-min)/r*26).toFixed(1)}`).join(' ');return `<svg class="spark" viewBox="0 0 120 32" aria-hidden="true"><polyline points="${pts}" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round" stroke-linecap="round"/></svg>`;}
const savedBrand=()=>{try{const id=Number(localStorage.getItem('analytics-brand'));return byBrand(id)?id:0;}catch{return 0;}};
function analyticsShell(){const id=state.analyticsBrand||state.brand||savedBrand()||state.brands[0]?.id;return `<section class="panel analytics" id="analytics"><div class="panel-head wrap"><h2>Social analytics <small class="muted">from Metricool</small></h2><div class="row wrap"><select id="analytics-brand" aria-label="Brand">${brandOptions(id)}</select><div class="tabs small">${[7,30,90].map(d=>`<button class="${(state.analyticsDays||30)===d?'active':''}" data-action="analytics-days" data-days="${d}">${d} days</button>`).join('')}</div></div></div><div id="analytics-body"><p class="hint"><span class="spinner small"></span> Loading analytics from Metricool…</p></div></section>`;}
async function loadAnalytics(){const id=Number($('#analytics-brand')?.value||state.brands[0]?.id);if(!id)return;state.analyticsBrand=id;const days=state.analyticsDays||30;try{const a=await api(`/brands/${id}/analytics?days=${days}`);if(!$('#analytics-body')||Number($('#analytics-brand').value)!==id)return;$('#analytics-body').innerHTML=analyticsView(a);}catch(e){if($('#analytics-body'))$('#analytics-body').innerHTML=`<div class="notice warning">${esc(e.message)}</div>`;}}
function analyticsView(a){
  const figures=a.figures.length?`<div class="an-figures">${a.figures.map(f=>`<div class="an-figure">${platform(f.network)}<small>${esc(f.label)}</small><strong>${fmt(f.value)}</strong>${spark(f.points)}</div>`).join('')}</div>`:'<p class="hint">Metricool returned no account figures for this period yet.</p>';
  const best=a.bestTimes.filter(b=>b.top.length).length?`<div class="an-best"><h3>Best times to post <small class="muted">(${esc(a.timeZone)}, last 4 weeks)</small></h3>${a.bestTimes.filter(b=>b.top.length).map(b=>`<div class="row wrap">${platform(b.network)} <strong>${esc(platformName(b.network))}</strong>${b.top.slice(0,3).map(t=>`<span class="chip">${esc(t.day)} ${String(t.hour).padStart(2,'0')}:00</span>`).join('')}</div>`).join('')}</div>`:'';
  const rows=a.posts.map(p=>{const keys=Object.keys(p.metrics||{}).sort((x,y)=>{const i=METRIC_ORDER.indexOf(x),j=METRIC_ORDER.indexOf(y);return (i<0?99:i)-(j<0?99:j);}).slice(0,5);return `<tr><td>${p.picture?`<img class="an-thumb" src="${esc(p.picture)}" alt="" loading="lazy" referrerpolicy="no-referrer">`:'<span class="an-thumb"></span>'}</td><td>${platform(p.network)}</td><td><div class="an-text">${esc(p.text||'(no text)')}</div>${p.studioPostId?`<button class="ap-chip link" data-action="detail" data-id="${p.studioPostId}">Studio: ${esc(p.studioTitle)}</button>`:''}</td><td class="nowrap">${p.date?esc(new Date(p.date).toLocaleDateString(undefined,{day:'numeric',month:'short'})):''}</td><td>${keys.map(k=>`<span class="chip"><small>${esc(metricName(k))}</small> ${fmt(p.metrics[k])}</span>`).join(' ')||'<span class="hint">No metrics yet</span>'}</td><td>${p.link?`<a href="${esc(p.link)}" target="_blank" rel="noopener">View ↗</a>`:''}</td></tr>`;}).join('');
  return `<p class="hint">${esc(a.brand)} · ${esc(a.from)} to ${esc(a.to)} · ${a.networks.map(n=>esc(platformName(n))).join(', ')}</p>${figures}${best}<h3 style="margin-top:22px">Published posts <small class="muted">${a.posts.length}</small></h3>${a.posts.length?`<div class="table-wrap"><table class="an-table"><thead><tr><th></th><th></th><th>Post</th><th>Date</th><th>Metrics</th><th></th></tr></thead><tbody>${rows}</tbody></table></div>`:'<p class="hint">No published posts in this period.</p>'}${a.errors.length?`<details class="hint" style="margin-top:14px"><summary>${a.errors.length} figure${a.errors.length===1?'':'s'} Metricool could not provide</summary><ul>${a.errors.map(e=>`<li>${esc(e)}</li>`).join('')}</ul></details>`:''}`;
}

// ---- Events for the pieces above ----
document.addEventListener('click',async e=>{
  const el=e.target.closest('[data-action]');if(!el)return;const action=el.dataset.action,id=Number(el.dataset.id);
  if(!['pv-more','regen','save-networks','autopilot-toggle','autopilot-run','analytics-days','premium-image','post-now'].includes(action))return;
  e.preventDefault();e.stopImmediatePropagation();
  if(action==='pv-more'){el.classList.toggle('open');return;}
  if(action==='analytics-days'){state.analyticsDays=Number(el.dataset.days);$('#analytics').outerHTML=analyticsShell();loadAnalytics();return;}
  el.disabled=true;const old=el.innerHTML;if(['regen','premium-image','autopilot-run'].includes(action))el.textContent='Working…';
  try{
    if(action==='regen'){const p=state.posts.find(x=>x.id===id);toast(el.dataset.part==='all'?'Rewriting the post and drawing a new image…':'Drawing a new premium image…');const styleId=el.dataset.part==='image'?(state.regenStyle||''):'';state.regenStyle='';await api(`/posts/${id}/regenerate`,{method:'POST',body:{part:el.dataset.part,version:p.version,styleId}});await refresh();render();detail(id);toast('Done. Review the new version.');}
    if(action==='save-networks'){const p=state.posts.find(x=>x.id===id),list=[...document.querySelectorAll('input[name="detail-network"]:checked')].map(x=>x.value);if(!list.length)throw Error('Keep at least one network.');await api(`/posts/${id}/networks`,{method:'PUT',body:{networks:list,version:p.version}});await refresh();render();detail(id);toast(`This post now goes to ${list.map(platformName).join(', ')}.`);}
    if(action==='autopilot-toggle'){const body={...autopilotValues(),paused:!state.autopilot.config.paused};const a=await api('/autopilot',{method:'PUT',body});showAutopilot(a);toast(a.config.paused?'Autopilot paused. No new posts are written.':`Autopilot is on. It writes posts each day at ${a.config.writeAt} (${a.config.timeZone}).`);}
    if(action==='autopilot-run'){const brandId=Number($('#ap-run-brand').value);const a=await api('/autopilot/run',{method:'POST',body:{brandId}});showAutopilot(a);toast(`Writing posts for ${byBrand(brandId)?.name}. They appear in Approvals in a few minutes.`);watchAutopilot();}
    if(action==='premium-image'){const d=readDraft();if(!state.session.aiEnabled)throw Error('An administrator can add an OpenAI API key under Settings to create premium creatives.');const headline=(d.headline||d.title||'').trim();if(!headline)throw Error('Write a headline or title first; it is set on the image.');toast('Drawing a premium creative. This takes up to a minute…');const a=await api(`/brands/${d.brandId}/creative`,{method:'POST',body:{headline,kicker:d.kicker||'',brief:d.creativeBrief||d.brief||d.caption.slice(0,400),styleId:state.creativeStyle||''}});state.creativeStyle='';d.layout='image';d.assetId=a.id;d.bgAssetId='';renderPage();toast('Premium creative ready.');}
    if(action==='post-now'){const saved=await saveDraft();if(saved)postNowConfirm(saved.id);}
  }catch(err){toast(err.message,true);}finally{if(el.isConnected){el.disabled=false;el.innerHTML=old;}}
},true);
document.addEventListener('change',e=>{
  if(e.target.name==='draft-network'&&state.draft){const d=readDraft();if(d.layout==='carousel'&&d.platform!=='LinkedIn')d.layout='editorial';renderPage();}
  if(e.target.id==='analytics-brand'){state.analyticsBrand=Number(e.target.value);try{localStorage.setItem('analytics-brand',e.target.value);}catch{}$('#analytics-body').innerHTML='<p class="hint"><span class="spinner small"></span> Loading analytics from Metricool…</p>';loadAnalytics();}
});
document.addEventListener('submit',async e=>{
  if(e.target.id!=='autopilot-form')return;e.preventDefault();e.stopImmediatePropagation();const btn=e.target.querySelector('button[type=submit]');btn.disabled=true;
  try{const a=await api('/autopilot',{method:'PUT',body:autopilotValues()});showAutopilot(a);toast(a.config.paused?'Autopilot saved. Turn it on when you are ready.':'Autopilot saved.');}catch(err){toast(err.message,true);}finally{if(btn.isConnected)btn.disabled=false;}
},true);
document.addEventListener('close',e=>{if(e.target.id==='modal')e.target.classList.remove('wide');},true);
