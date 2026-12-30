using System.Collections.Generic;
using System.Text;

namespace Navegador
{
    // Page tools as ready-to-run scripts, sent the same way as Script.Find: tab_navigate(id, PageTools.X()).
    // No UI and no engine here. The engine hands nothing back (Script.Wrap ends in "void 0"), so whatever
    // has to be told to the user is drawn in the page.
    //
    // Rules for the JavaScript below, because Script.Wrap turns every space and line break into a tab:
    //  - every statement ends in ';' (no automatic semicolon insertion) and there are no // comments;
    //  - only single quotes, so the C# verbatim strings stay readable;
    //  - no innerHTML or eval, so pages with Trusted Types or a strict CSP do not stop them;
    //  - styles go through constructed stylesheets or element.style, never a <style> element.
    // tests/PageToolsTest.mjs reads the "const string XxxJs = @"..."" blocks from this file and runs them.
    static class PageTools
    {
        // Human verification, sign-in and payment: Lighten and HideAds do not touch these.
        const string Guard = "iframe[src*='challenges.cloudflare.com'],iframe[src*='recaptcha'],iframe[src*='hcaptcha'],"
            + "iframe[src*='arkoselabs'],iframe[src*='stripe.com'],iframe[src*='paypal.com'],iframe[src*='adyen'],"
            + "iframe[src*='braintree'],iframe[src*='accounts.google.com'],.cf-turnstile,.g-recaptcha,.h-captcha,"
            + "#challenge-form,#challenge-stage,[id*='captcha' i],[class*='captcha' i],input[type='password'],"
            + "input[autocomplete^='cc-'],input[autocomplete='one-time-code'],form[action*='checkout' i],form[action*='login' i]";

        // Generic names only. Short on purpose: each entry is a chance to hide something real.
        const string AdSelectors = "ins.adsbygoogle,[id^='div-gpt-ad'],[id^='google_ads_'],[data-ad-slot],[data-ad-unit],"
            + ".ad-slot,.ad-banner,.ad-container,.ad-wrapper,.advertisement,[id^='taboola-'],.trc_related_container,"
            + ".OUTBRAIN,[id^='outbrain_'],iframe[src*='doubleclick.net'],iframe[src*='googlesyndication.com'],"
            + "iframe[src*='amazon-adsystem.com'],iframe[src*='adnxs.com'],iframe[src*='criteo.'],"
            + "iframe[src*='taboola.com'],iframe[src*='outbrain.com']";

        const string ReaderJs = @"function(dark,size,en){
var D=document,R=D.documentElement,old=D.querySelector('ml-reader');
if(old){old.__close();return;}
if(!D.body){return;}
var T=function(p,e){return en?e:p;};
var JUNK=/comment|share|social|related|promo|newsletter|sidebar|advert|\bads?\b|banner|cookie|popup|breadcrumb|widget|footer|\bnav|menu|recommend|subscribe|coment|relacionad|publicidade/i;
var len=function(e){return (e.textContent||'').replace(/\s+/g,' ').trim().length;};
var links=function(e){var n=0,a=e.getElementsByTagName('a'),i;for(i=0;i<a.length;i++){n+=len(a[i]);}return n/(len(e)||1);};
var junk=function(e){return JUNK.test((e.getAttribute('class')||'')+' '+(e.id||'')+' '+(e.getAttribute('role')||''));};
var shown=function(e){var s=getComputedStyle(e);return s.display!=='none'&&s.visibility!=='hidden'&&e.getAttribute('aria-hidden')!=='true';};
var inJunk=function(e){for(;e&&e!==D.body;e=e.parentElement){if(/^(NAV|ASIDE|FOOTER|FORM)$/.test(e.tagName)||(junk(e)&&(links(e)>0.25||len(e)<600))){return true;}}return false;};
var scores=new Map(),paras=[];
var add=function(e,v){if(e&&e!==R){scores.set(e,(scores.get(e)||0)+v);}};
Array.prototype.slice.call(D.body.querySelectorAll('p,pre,blockquote,div,td'),0,5000).forEach(function(p){
var n=len(p);
if(/^(DIV|TD)$/.test(p.tagName)){var own=0;p.childNodes.forEach(function(c){if(c.nodeType===3){own+=c.textContent.trim().length;}});if(own<80){return;}n=own;}
if(n<25||!shown(p)||inJunk(p)){return;}
var v=1+(p.textContent.split(',').length-1)+Math.min(n/100,4);
paras.push([p,n]);
var base=/^(DIV|TD)$/.test(p.tagName)?p:p.parentElement;
add(base,v);add(base&&base.parentElement,v/2);
});
var best=null,top=0;
scores.forEach(function(v,e){
v*=1-links(e);
if(e.matches('article,main,[role=main],[itemprop=articleBody]')){v*=1.3;}
if(junk(e)){v*=0.5;}
if(v>top){top=v;best=e;}
});
var inside=function(e){var n=0;paras.forEach(function(x){if(e.contains(x[0])){n+=x[1];}});return n;};
while(best&&best!==D.body&&best.parentElement&&!best.matches('article,[itemprop=articleBody]')&&inside(best.parentElement)>inside(best)*1.25&&links(best.parentElement)<0.3){best=best.parentElement;}
var host=D.createElement('ml-reader'),root=host.attachShadow({mode:'open'}),sheet=new CSSStyleSheet();
var el=function(tag,text,cls){var e=D.createElement(tag);if(text){e.textContent=text;}if(cls){e.className=cls;}return e;};
var fg=dark?'#ddd':'#1b1b1b',bg=dark?'#111':'#fbfaf7',link=dark?'#8ab4f8':'#0b57d0';
var close=el('button',T('Fechar','Close'));
var btn='button{font:14px sans-serif;padding:8px 16px;border:1px solid '+link+';background:'+bg+';color:'+link+';border-radius:4px}';
if(!best||inside(best)<400){
sheet.replaceSync(':host{all:initial!important;position:fixed!important;left:8px!important;right:8px!important;bottom:8px!important;z-index:2147483647!important;display:block!important;padding:12px!important;background:'+bg+'!important;color:'+fg+'!important;font:15px sans-serif!important;border:1px solid '+link+'!important}p{margin:0 0 8px}'+btn);
root.adoptedStyleSheets=[sheet];
root.append(el('p',T('Não há um artigo para o modo leitura nesta página.','There is no article to read on this page.')),close);
host.__close=function(){host.remove();};
close.onclick=host.__close;
R.appendChild(host);
return;
}
var meta=function(s){var m=D.querySelector(s);return m?(m.getAttribute('content')||m.textContent||'').replace(/\s+/g,' ').trim():'';};
var h1=D.querySelector('h1');
var title=meta('meta[property=\'og:title\']')||(h1?h1.textContent.trim():'')||D.title;
var by=meta('meta[name=author]')||meta('[itemprop=author] [itemprop=name]')||meta('[rel=author]')||meta('[itemprop=author]')||meta('.byline')||meta('.author');
var when=D.querySelector('time[datetime]');
var line=[by.slice(0,120),when?when.textContent.trim():''].filter(Boolean).join(' · ');
var KEEP=/^(P|H1|H2|H3|H4|H5|H6|UL|OL|LI|BLOCKQUOTE|PRE|CODE|EM|STRONG|B|I|U|SUB|SUP|BR|HR|FIGURE|FIGCAPTION|TABLE|THEAD|TBODY|TR|TD|TH|A|IMG|DIV|DL|DT|DD)$/;
var DROP=/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|IFRAME|FORM|NAV|ASIDE|FOOTER|BUTTON|INPUT|SELECT|TEXTAREA|SVG|CANVAS|VIDEO|AUDIO|OBJECT|EMBED|DIALOG)$/;
var total=len(best);
var copy=function(src,dst){
src.childNodes.forEach(function(c){
if(c.nodeType===3){dst.appendChild(D.createTextNode(c.textContent));return;}
if(c.nodeType!==1){return;}
var t=c.tagName.toUpperCase();
if(DROP.test(t)||!shown(c)){return;}
if(junk(c)&&len(c)<total*0.5&&!/^(IMG|FIGURE|PICTURE)$/.test(t)){return;}
if(t==='H1'&&c.textContent.trim()===title){return;}
if(t==='IMG'){
var s=c.getAttribute('data-src')||c.getAttribute('data-lazy-src')||c.getAttribute('data-original')||c.currentSrc||c.getAttribute('src')||'';
if(!s||(c.complete&&c.naturalWidth>1&&c.naturalWidth<60)){return;}
var u;try{u=new URL(s,D.baseURI);}catch(x){return;}
if(!/^(https?:|data:image)/.test(u.href)){return;}
var im=el('img');im.loading='lazy';im.alt=c.alt||'';im.src=u.href;dst.appendChild(im);return;
}
if(!KEEP.test(t)){copy(c,dst);return;}
var n=el(t.toLowerCase());
if(t==='A'&&/^(https?|mailto):/.test(c.href)){n.href=c.href;}
if(c.colSpan>1){n.colSpan=c.colSpan;}
if(c.rowSpan>1){n.rowSpan=c.rowSpan;}
copy(c,n);dst.appendChild(n);
});
};
var art=el('article');
art.append(el('h1',title));
if(line){art.append(el('p',line,'by'));}
copy(best,art);
var px=18*size/100;
sheet.replaceSync(':host{all:initial!important;display:block!important;min-height:100vh!important;background:'+bg+'!important;color:'+fg+'!important;font:'+px+'px/1.6 Georgia,serif!important}article{max-width:36em;margin:0 auto;padding:12px 14px 60px;overflow-wrap:break-word}h1{font:bold 1.5em/1.25 sans-serif}h2,h3,h4{font-family:sans-serif;line-height:1.3}a{color:'+link+'}img{max-width:100%;height:auto;display:block;margin:12px auto}figure{margin:12px 0}figcaption,.by{font:0.8em sans-serif;opacity:0.7}pre{white-space:pre-wrap;font-size:0.8em}table{display:block;overflow-x:auto;border-collapse:collapse}td,th{border:1px solid #888;padding:4px}blockquote{margin:0;padding-left:12px;border-left:3px solid #888}'+btn+'button{display:block;margin:10px 10px 0 auto}');
root.adoptedStyleSheets=[sheet];
root.append(close,art);
var y=scrollY,hidden=[];
var hide=function(e){hidden.push([e,e.style.getPropertyValue('display'),e.style.getPropertyPriority('display')]);e.style.setProperty('display','none','important');};
D.querySelectorAll('video,audio').forEach(function(m){m.pause();});
Array.prototype.forEach.call(R.children,function(e){if(e.tagName!=='HEAD'){hide(e);}});
var over=R.style.getPropertyValue('overflow'),overP=R.style.getPropertyPriority('overflow');
R.style.setProperty('overflow','auto','important');
R.appendChild(host);
scrollTo(0,0);
host.__close=function(){
host.remove();
hidden.forEach(function(h){h[0].style.setProperty('display',h[1],h[2]);});
R.style.setProperty('overflow',over,overP);
scrollTo(0,y);
};
close.onclick=host.__close;
}";

        const string LightenJs = @"function(guard){
var D=document,W=window;
if(!D.body||W._cf_chl_opt||D.querySelector('#challenge-running,#challenge-stage,#challenge-form')){return;}
var safe=function(e){return !!(e.closest(guard)||e.querySelector(guard));};
if(!W.__mlLight){
W.__mlLight=true;
var s=new CSSStyleSheet();
s.replaceSync('*,*::before,*::after{animation-duration:1ms!important;animation-delay:0s!important;animation-iteration-count:1!important;transition:none!important;scroll-behavior:auto!important}');
D.adoptedStyleSheets=Array.from(D.adoptedStyleSheets).concat(s);
D.addEventListener('play',function(ev){
var m=ev.target;
if(navigator.userActivation&&!navigator.userActivation.isActive&&m.pause&&!m.__mlOk){m.pause();}else{m.__mlOk=true;}
},true);
}
D.querySelectorAll('video,audio').forEach(function(m){
if(m.__mlOk){return;}
m.autoplay=false;m.removeAttribute('autoplay');m.preload='none';m.pause();
});
var H=innerHeight,V=innerWidth,all=D.body.getElementsByTagName('*'),text=D.body.innerText.length,cut=[],i,e,st,r,a,t;
var CONSENT=/cookie|consent|lgpd|gdpr|privacidade|privacy|consentimento/i;
for(i=0;i<all.length&&i<6000;i++){
e=all[i];
st=getComputedStyle(e);
if((st.position!=='fixed'&&st.position!=='sticky')||st.display==='none'||st.visibility==='hidden'){continue;}
r=e.getBoundingClientRect();
a=Math.max(0,Math.min(r.right,V)-Math.max(r.left,0))*Math.max(0,Math.min(r.bottom,H)-Math.max(r.top,0));
if(a<V*H*0.3){continue;}
t=e.innerText||'';
if(safe(e)||e.shadowRoot||e.tagName.indexOf('-')>0){continue;}
if(CONSENT.test(t+' '+e.id+' '+e.getAttribute('class'))){continue;}
if(e.querySelector('input:not([type=hidden]):not([type=email]),select,textarea')){continue;}
if(e.matches('main,article')||e.querySelector('main,article')||(t.length>1500&&t.length>text*0.5)){continue;}
cut.push(e);
}
cut.forEach(function(x){x.style.setProperty('display','none','important');});
if(cut.length){
[D.documentElement,D.body].forEach(function(x){
if(getComputedStyle(x).overflowY==='hidden'){x.style.setProperty('overflow','auto','important');}
if(getComputedStyle(x).position==='fixed'){x.style.setProperty('position','static','important');}
});
}
D.querySelectorAll('img:not([loading]),iframe:not([loading])').forEach(function(x){
if(!safe(x)&&x.getBoundingClientRect().top>H*1.5){x.loading='lazy';}
});
}";

        const string HideAdsJs = @"function(list){
var D=document,W=window;
if(W._cf_chl_opt||D.querySelector('#challenge-running,#challenge-stage,#challenge-form')){return;}
var s=W.__mlAds;
if(!s){
s=W.__mlAds=new CSSStyleSheet();
var timer=0;
var keep=function(){
timer=0;
if(Array.from(D.adoptedStyleSheets).indexOf(s)<0){D.adoptedStyleSheets=Array.from(D.adoptedStyleSheets).concat(s);}
};
keep();
new MutationObserver(function(){if(!timer){timer=setTimeout(keep,1000);}}).observe(D.documentElement,{childList:true,subtree:true});
}
while(s.cssRules.length){s.deleteRule(0);}
list.forEach(function(q){
try{D.querySelector(q);s.insertRule(q+'{display:none!important}',s.cssRules.length);}catch(x){}
});
}";

        const string MediaJs = @"function(pause){
document.querySelectorAll('video,audio').forEach(function(m){
if(pause){
if(!m.paused){m.__mlPaused=true;m.pause();}
}else if(m.__mlPaused){
m.__mlPaused=false;m.__mlOk=true;
var p=m.play();if(p){p.catch(function(){});}
}
});
}";

        const string ScrollTopJs = @"function(){
scrollTo({top:0,behavior:'instant'});
var all=document.getElementsByTagName('*'),i,e;
for(i=0;i<all.length&&i<5000;i++){
e=all[i];
if(e.scrollTop>0&&e.clientHeight>innerHeight*0.5){e.scrollTop=0;}
}
}";

        const string PageInfoJs = @"function(en){
var D=document,old=D.querySelector('ml-info');
if(old){old.remove();return;}
var T=function(p,e){return en?e:p;};
var nav=performance.getEntriesByType('navigation')[0],res=performance.getEntriesByType('resource');
var bytes=(nav?nav.transferSize:0),hidden=0;
res.forEach(function(r){bytes+=r.transferSize;if(!r.transferSize&&!r.decodedBodySize){hidden++;}});
var load=nav&&nav.loadEventEnd?(nav.loadEventEnd/1000).toFixed(1)+' s':T('ainda carregando','still loading');
var size=bytes>=1048576?(bytes/1048576).toFixed(1)+' MB':Math.round(bytes/1024)+' KB';
var rows=[
[T('Título','Title'),D.title||'-'],
[T('Endereço','Address'),location.host||location.protocol],
[T('Idioma','Language'),D.documentElement.lang||'-'],
[T('Imagens','Images'),D.images.length],
[T('Scripts','Scripts'),D.scripts.length],
[T('Recursos','Resources'),res.length],
[T('Transferido','Transferred'),(hidden?T('pelo menos ','at least '):'')+size],
[T('Carregou em','Loaded in'),load]
];
var host=D.createElement('ml-info'),root=host.attachShadow({mode:'open'}),s=new CSSStyleSheet();
s.replaceSync(':host{all:initial!important;position:fixed!important;left:8px!important;right:8px!important;bottom:8px!important;max-height:70vh!important;overflow:auto!important;z-index:2147483647!important;display:block!important;padding:12px!important;background:#1b1b1b!important;color:#eee!important;font:14px/1.5 sans-serif!important;border:1px solid #888!important}p{margin:0;overflow-wrap:anywhere}b{color:#8ab4f8}button{font:14px sans-serif;margin-top:8px;padding:8px 16px}');
root.adoptedStyleSheets=[s];
rows.forEach(function(r){
var p=D.createElement('p'),b=D.createElement('b');
b.textContent=r[0]+': ';p.append(b,String(r[1]));root.append(p);
});
var c=D.createElement('button');
c.textContent=T('Fechar','Close');
c.onclick=function(){host.remove();};
root.append(c);
D.documentElement.appendChild(host);
}";

        static string Call(string function, string arguments)
        {
            return Script.Wrap("(" + function + ")(" + arguments + ")");
        }

        static string Bool(bool value) { return value ? "true" : "false"; }

        // Clean article over the page; "Close" or a second call brings the page back as it was.
        public static string Reader(bool dark, int fontPercent, bool english)
        {
            if (fontPercent < 50) fontPercent = 50;
            if (fontPercent > 250) fontPercent = 250;
            return Call(ReaderJs, Bool(dark) + "," + fontPercent + "," + Bool(english));
        }

        // Stops autoplay and animations, hides large overlays (never cookie or consent dialogs, and clicks
        // nothing), marks images further down as lazy. Safe to call again.
        public static string Lighten()
        {
            return Call(LightenJs, Script.Quote(Guard));
        }

        // Cosmetic only: ads are hidden, but still downloaded, still run and still track.
        public static string HideAds(IEnumerable<string> extraSelectors = null)
        {
            var list = new StringBuilder("[");
            foreach (string s in AdSelectors.Split(',')) list.Append(Script.Quote(s)).Append(',');
            if (extraSelectors != null)
                foreach (string s in extraSelectors)
                    if (!string.IsNullOrWhiteSpace(s) && s.IndexOfAny(new[] { '{', '}' }) < 0) list.Append(Script.Quote(s.Trim())).Append(',');
            return Call(HideAdsJs, list.Append(']').ToString());
        }

        // Pauses what is playing in the page itself (not inside frames); false resumes what this paused.
        public static string Media(bool pause) { return Call(MediaJs, Bool(pause)); }

        public static string ScrollTop() { return Call(ScrollTopJs, ""); }

        // A panel in the page, since no value comes back to the shell. A second call closes it.
        public static string PageInfo(bool english = false) { return Call(PageInfoJs, Bool(english)); }
    }
}
