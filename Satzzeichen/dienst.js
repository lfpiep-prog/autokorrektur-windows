// Lokaler Dienst fuer fehlende Satzzeichen, nur auf 127.0.0.1. Antwort: je Wort "Zeichen<TAB>neuer Satz"
const http = require('http'), { Satzzeichen } = require('./satzzeichen.js');
Satzzeichen.create(__dirname).then(async m => {
  await m.predict('das ist ein test wie geht es dir');
  http.createServer((q, r) => { const b = []; q.on('data', x => b.push(x)); q.on('end', async () => {
    try { const w = await m.predict(Buffer.concat(b).toString('utf8')); r.setHeader('Content-Type', 'text/plain; charset=utf-8'); r.end(w.map(x => x.p + '\t' + (x.seg ? 1 : 0)).join('\n')); }
    catch (e) { r.statusCode = 500; r.end(); } }); }).listen(8932, '127.0.0.1');
});
