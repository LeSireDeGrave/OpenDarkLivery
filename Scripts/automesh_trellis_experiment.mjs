// SPDX-License-Identifier: GPL-3.0-or-later
// Run only with image folders whose inputs you may upload to the public demo.
import {readFile, writeFile} from 'node:fs/promises';
import {randomUUID} from 'node:crypto';
import {resolve, sep} from 'node:path';
import {pathToFileURL} from 'node:url';

const base = new URL('https://trellis-community-trellis.hf.space/gradio_api/');
const names = process.argv.slice(2);
if (names.length === 0) throw new Error('Provide one folder containing entree.png for each public reference.');
const config = await (await request('/config')).json();
for (const name of names) {
    const folder = pathToFileURL(resolve(name) + sep);
    try { await run(folder); }
    catch (error) {
        process.exitCode = 1;
        await writeFile(new URL('trellis-error.txt', folder), String(error.stack ?? error));
        console.error(name, String(error));
    }
}

async function run(folder) {
    const session = randomUUID();
    const form = new FormData();
    form.append('files', new Blob([await readFile(new URL('entree.png', folder))], {type:'image/png'}),
        'vinish-cc-by-4.0.png');
    const [path] = await (await request('upload', {method:'POST', body:form})).json();
    const input = {path, meta:{_type:'gradio.FileData'}};
    await call('start_session', []);
    const [image] = await call('preprocess_image', [input]);
    const options = [image, [], null, 48603, 7.5, 12, 3, 12, 'stochastic', .95, 1024];
    const output = await call('generate_and_extract_glb', options);
    const file = output.find(part => part?.url?.includes('.glb'));
    if (!file) throw new Error('TRELLIS did not return a GLB');
    const result = await request(file.url);
    const bytes = Buffer.from(await result.arrayBuffer());
    if (bytes.toString('ascii', 0, 4) !== 'glTF') throw new Error('Unexpected TRELLIS file type');
    await writeFile(new URL('TRELLIS.glb', folder), bytes);
    console.log(folder.pathname, bytes.length);

    async function call(api, data) {
        const dependency = config.dependencies.find(item => item.api_name === api);
        const queue = await request('queue/join', {method:'POST', headers:{'content-type':'application/json'},
            body:JSON.stringify({data, session_hash:session, fn_index:dependency.id, event_data:null,
                trigger_id:dependency.targets[0][0]})});
        const {event_id:id} = await queue.json();
        const feed = await request('queue/data?session_hash=' + session);
        const reader = feed.body.getReader();
        const decoder = new TextDecoder();
        let buffer = '';
        const log = [];
        try {
            for (;;) {
                const {done, value} = await reader.read();
                if (done) throw new Error(api + ' closed without result');
                buffer += decoder.decode(value, {stream:true});
                const lines = buffer.split('\n');
                buffer = lines.pop();
                for (const line of lines) {
                    if (!line.startsWith('data: ')) continue;
                    const event = JSON.parse(line.slice(6));
                    log.push(event);
                    if (event.msg === 'unexpected_error' || event.msg === 'server_stopped')
                        throw new Error(api + ' ' + JSON.stringify(event));
                    if (event.event_id !== id || event.msg !== 'process_completed') continue;
                    if (!event.success) throw new Error(api + ' ' + JSON.stringify(event.output));
                    return event.output.data;
                }
            }
        } finally {
            await writeFile(new URL('trellis-' + api + '.sse', folder), log.map(event => JSON.stringify(event)).join('\n'));
            await reader.cancel();
        }
    }
}

async function request(path, options = {}) {
    const url = new URL(path, base);
    if (url.origin !== base.origin) throw new Error('Unexpected output origin');
    const result = await fetch(url, {...options, signal:AbortSignal.timeout(240000)});
    if (!result.ok) throw new Error(url.pathname + ' ' + result.status + ' ' + (await result.text()).slice(0, 400));
    return result;
}
