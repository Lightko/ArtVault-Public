import * as util from './util.js?v=1.1.0-fix7';
import { handlers, bootstrap } from './app.js?v=1.1.0-fix7';

// Safe expose: window.nav is read-only (Navigator), so never use Object.assign blindly
function expose(obj) {
  for (const [k, v] of Object.entries(obj)) {
    window[k] = v;
  }
}

expose(util);
expose(handlers);

bootstrap().catch(e => {
  console.error(e);
  util.showBootError('Ошибка', util.escHtml(String(e)));
});
