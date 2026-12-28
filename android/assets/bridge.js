// Called from evaluateJavascript in the main frame only. No native JS interface.
(() => {
  'use strict';
  const config = __NATIVE_PREFERENCES__;
  const key = '__banyi_' + config.session;
  if (location.origin !== (config.sample ? 'https://sample.banyi.invalid' : 'https://web.telegram.org')) return false;
  const packets = [];
  let receive = null;
  const localChannel = {
    postMessage(p) { if (packets.length < 64) packets.push(p); },
    addEventListener(_,f) { receive=f; },
    removeEventListener(_,f) { if (receive===f) receive=null; }
  };
  window[key] = (packet) => {
    if (packet) { if (receive) receive({data:packet}); return; }
    return packets.splice(0,64);
  };
  return (
__READER_SCRIPT__
  );
})()
