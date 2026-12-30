// Runs inside every page (page scripts can see it, so it carries nothing secret): tells the phone when a field needs
// its native keyboard or list. The value of a password field never leaves the page.
module.exports = function () {
  if (window.__meulab) return; window.__meulab = true;
  const say = o => { try { window.meulabSay(JSON.stringify(o)); } catch (e) {} };
  const deep = () => { let a = document.activeElement; while (a && a.shadowRoot && a.shadowRoot.activeElement) a = a.shadowRoot.activeElement; return a; };
  const noText = /^(button|submit|reset|checkbox|radio|file|image|range|color|hidden)$/;
  const editable = e => e && (e.isContentEditable || e.tagName === 'TEXTAREA' || (e.tagName === 'INPUT' && !noText.test(e.type))) && !e.readOnly && !e.disabled;
  const tell = () => {
    const e = deep(); if (!editable(e)) return say({ t: 'blur' });
    const secret = e.type === 'password';
    say({ t: 'focus', kind: e.isContentEditable ? 'rich' : e.tagName === 'TEXTAREA' ? 'area' : e.type, value: secret ? '' : String(e.isContentEditable ? e.innerText : e.value).slice(0, 4000), label: String(e.getAttribute('aria-label') || e.placeholder || e.name || '').slice(0, 80) });
  };
  addEventListener('focusin', tell, true); addEventListener('focusout', () => setTimeout(tell, 0), true);
  addEventListener('mousedown', ev => {
    const s = ev.composedPath().find(n => n.tagName === 'SELECT'); if (!s || s.disabled || !ev.isTrusted) return;
    ev.preventDefault(); window.__meulabSelect = s;
    say({ t: 'select', multiple: s.multiple, options: [...s.options].slice(0, 500).map(o => ({ text: o.text.slice(0, 120), on: o.selected, off: o.disabled })) });
  }, true);
};
