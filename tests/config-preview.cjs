// Isolated preview of the actual embedded HTML. No requests to Jellyfin, no data writes.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const source = path.resolve('src/Starbase.Plugin/Modules/DvdPlayer/Pages/dvd-player.html');
const posterRoot = 'C:/ProgramData/Jellyfin/Server/data/starbase/dvd-player/metadata';
const posters = {};
if (fs.existsSync(posterRoot)) for (const dir of fs.readdirSync(posterRoot)) {
    try {
        const m = JSON.parse(fs.readFileSync(path.join(posterRoot, dir, 'metadata.json')));
        if (m.posterFile && path.basename(m.posterFile) === m.posterFile) posters[m.name] = path.join(posterRoot, dir, m.posterFile);
    } catch {}
}
const names = ['Buck Rogers in the 25th Century', 'Doctor Who: The Robots of Death', 'Raiders of the Lost Ark', 'Pinocchio', 'Love Actually', 'Starship Troopers'];
const fixture = { catalog: { libraries: [{id:'library-one',name:'DVD ISO',path:'X:\\DVD ISO',enabled:true,discs:[]}] }, metadata:{} };
names.forEach((name,i) => {
    fixture.metadata['title-'+i] = {name,year:[1979,1977,1981,1940,2003,1997][i],status:i===5?'unmatched':'matched',posterPath:posters[name]?'poster/'+i:null};
    for(let j=0;j<(i===0?3:i===5?2:1);j++) fixture.catalog.libraries[0].discs.push({id:'disc-'+i+'-'+j,metadataId:'title-'+i,name,relativePath:name+'/Disc '+(j+1)+'.iso',state:'ready',discNumber:i===0?j+1:null,sideNumber:i===5?j+1:null});
});
const ffmpegRecord = JSON.parse(fs.readFileSync('tools/ffmpeg/downloads.lock.json', 'utf8')).find(p => p.rid === 'win-x64');
const nativeRecords = JSON.parse(fs.readFileSync('tools/dvdnav/native-packages.lock.json', 'utf8'));
const nativeVersion = name => nativeRecords.find(p => p.file.includes('-' + name + '-')).file.split('-' + name + '-')[1].split('-')[0];
const about = {
    version: fs.readFileSync('src/Starbase.Plugin/Starbase.Plugin.csproj', 'utf8').match(/<Version>([^<]+)<\/Version>/)[1],
    pluginDirectory: 'C:/ProgramData/Jellyfin/Server/plugins/Starbase',
    dataDirectory: 'C:/ProgramData/Jellyfin/Server/data/starbase/dvd-player',
    components: [
        {name:'FFmpeg',version:ffmpegRecord.archive.slice(7).split('-win64-')[0],purpose:'Video processing and streaming',url:'https://ffmpeg.org/'},
        {name:'libdvdnav',version:nativeVersion('libdvdnav'),purpose:'DVD menu navigation',url:'https://www.videolan.org/developers/libdvdnav.html'},
        {name:'libdvdread',version:nativeVersion('libdvdread'),purpose:'DVD structure reading',url:'https://www.videolan.org/developers/libdvdnav.html'}
    ]
};
const stub = `
window.fixture=${JSON.stringify(fixture)};
window.previewRequests=[];
window.previewScan={state:'idle',running:false};
if(location.search.includes('empty'))fixture.catalog.libraries=[];
window.ApiClient={getUrl:p=>'/'+p,accessToken:()=> 'preview-only',getJSON:async()=>({Path:'X:\\\\'}),getDrives:async()=>[],ajax:async o=>{
 previewRequests.push(o);let p=o.url;
 if(p.endsWith('/About'))return ${JSON.stringify(about)};
 if(p.endsWith('/Filters'))return {noFilter:{id:'none',name:'None'},categories:[]};
 if(p.endsWith('/Libraries')&&o.type==='PUT'){fixture.catalog.libraries=JSON.parse(o.data).map((x,i)=>({...x,id:x.id==='00000000-0000-0000-0000-000000000000'?'saved-'+i:x.id,name:x.path.split(/[\\\\/]/).pop(),enabled:true,discs:[]}));return [];}
 if(p.endsWith('/Libraries'))return JSON.parse(JSON.stringify({...fixture,dataPath:'preview data',scan:previewScan}));
 if(p.endsWith('/Scan'))return previewScan={state:'running',running:true,jobId:'job',libraryId:fixture.catalog.libraries[0].id,stage:'Scanning disc',processed:1,total:9};
 if(p.endsWith('/Cancel'))return previewScan={...previewScan,state:'cancelled',running:false,stage:'Scan cancelled'};
 if(p.endsWith('/Search'))return {results:[{candidateId:'choice',name:'Identified fixture',year:2000,type:'Movie'}],errors:[]};
 if(p.endsWith('/Apply'))return {message:'Metadata saved'};
 if(p.endsWith('/Metadata'))return {queryName:'Buck Rogers',queryYear:1979,metadata:fixture.metadata['title-0']};
 if(p.endsWith('/Log'))return {lines:[],hasOlder:false};
 throw Error('Unhandled preview request '+p);
}};
window.Dashboard={DirectoryBrowser:class {show(o){window.previewPickerOptions=o;let d=document.createElement('dialog');d.innerHTML='<h2>Select a server folder</h2><p>Local preview picker</p><input value="X:\\\\New library"><button>Use this folder</button><button>Cancel</button>';document.body.append(d);this.d=d;d.querySelectorAll('button')[0].onclick=()=>o.callback(d.querySelector('input').value);d.querySelectorAll('button')[1].onclick=()=>this.close();d.showModal();}close(){if(this.d){this.d.close();this.d.remove();}}}};
addEventListener('DOMContentLoaded',()=>document.querySelector('[data-role="page"]').dispatchEvent(new Event('pageshow')));
`;
const css = `<style>body{margin:0;background:#141416;color:#eee;font:15px system-ui} .content-primary{padding:24px 30px} h1{font-size:28px}button,input{font:inherit}button.raised{border:0;border-radius:5px;background:#33363a;color:#eee;padding:10px 15px;margin:5px 5px 5px 0;cursor:pointer}button.button-submit{background:#00a4dc;color:#fff}button:disabled{opacity:.45;cursor:default}.inputContainer{margin:15px 0}.inputLabel{display:block}input{background:#282a30;color:#eee;border:1px solid #666;padding:8px}dialog{color:#eee;background:#25262b;border:1px solid #666;border-radius:8px;padding:24px}#previewLabel{padding:8px 30px;background:#222;color:#aaa;font-size:12px}</style>`;
const previewTemplates = new Map();
let previewArtworkView = 'Poster';
const previewImages = new Map();
const collectionPreview = `
const previewCollections = ['adventure','classics','favorites'].map((art,index) => ({
    id:'00000000-0000-4000-8000-00000000000'+index, art
}));
Object.assign(window.ApiClient, {
    getCurrentUserId: () => 'preview-user',
    getUrl: (path,options) => '/' + path + (options?.parentId ? '?parentId='+options.parentId : ''),
    getScaledImageUrl: (id, options) => '/preview/collection-art/' + (previewCollections.find(c=>c.id===id)?.art || 'adventure') + '-' + options.type + '.jpg',
    getJSON: async path => {
        if (path.startsWith('/Items?parentId=')) {
            const index = previewCollections.findIndex(c=>path.endsWith(c.id));
            const count = [12,5,1][index];
            return { TotalRecordCount:count, Items:Array.from({length:count},(_,i)=>({
                Id:'00000000-0000-4000-9000-'+String(index*100+i).padStart(12,'0'),
                Name:'Film '+(i+1), ProviderIds:{Tmdb:String(1000+i)}, ImageTags:{Primary:'poster',Thumb:'thumbnail'}
            })) };
        }
        if (path !== '/Items') throw Error('Unexpected collection request ' + path);
        return { Items:location.search.includes('empty') ? [] : [
            { Id:previewCollections[0].id, Name:'Adventure films', ChildCount:12, ImageTags:{Primary:'poster',Thumb:'thumbnail'} },
            { Id:previewCollections[1].id, Name:'Cinema classics', ChildCount:5, ImageTags:{Primary:'poster',Thumb:'thumbnail'} },
            { Id:previewCollections[2].id, Name:'Festival favorites', ChildCount:1 }
        ] };
    }
});`;
const server = http.createServer(async (req,res)=>{
    const pathname = new URL(req.url, 'http://localhost').pathname;
    if (pathname === '/Starbase/EnhancedCollections/Templates/Editor') {
        res.setHeader('Content-Type','text/html; charset=utf-8');
        res.end(fs.readFileSync('src/Starbase.Plugin/Modules/EnhancedCollections/Pages/editor.html'));
        return;
    }
    if (pathname === '/Starbase/EnhancedCollections/Preferences/Artwork') {
        if (req.method === 'GET') {
            res.setHeader('Content-Type', 'application/json');
            res.end(JSON.stringify({ view:previewArtworkView }));
        } else if (req.method === 'PUT') {
            const chunks = [];
            for await (const chunk of req) chunks.push(chunk);
            try {
                const { view } = JSON.parse(Buffer.concat(chunks).toString());
                if (!['Poster','Thumbnail'].includes(view)) throw Error();
                previewArtworkView = view;
                res.writeHead(204);
            } catch { res.writeHead(400); }
            res.end();
        } else { res.writeHead(405); res.end(); }
        return;
    }
    const cover = pathname.match(/^\/preview\/collection-art\/((?:adventure|classics)-(?:Primary|Thumb)\.jpg)$/);
    if (cover) {
        res.setHeader('Content-Type','image/jpeg');
        res.end(fs.readFileSync(path.join(__dirname, 'fixtures/collection-art', cover[1])));
        return;
    }
    const imageRoute = pathname.match(/^\/Starbase\/EnhancedCollections\/Templates\/([\da-f-]+)\/(images\/[\da-f]+\.(?:png|jpg|webp))$/i);
    if (imageRoute) {
        const file = previewImages.get(imageRoute[1])?.get(imageRoute[2]);
        if (!file) { res.writeHead(404); res.end(); return; }
        res.setHeader('Content-Type',file.type); res.end(Buffer.from(await file.arrayBuffer())); return;
    }
    const templateRoute = pathname.match(/^\/Starbase\/EnhancedCollections\/Templates(?:\/([\da-f-]+))?$/i);
    if (templateRoute) {
        const id = templateRoute[1];
        res.setHeader('Content-Type', 'application/json');
        if (req.method === 'PUT' && id) {
            const chunks = [];
            for await (const chunk of req) chunks.push(chunk);
            try {
                const body = Buffer.concat(chunks), contentType = req.headers['content-type'];
                const form = contentType?.startsWith('multipart/form-data')
                    ? await new Response(body,{headers:{'Content-Type':contentType}}).formData() : null;
                const doc = JSON.parse(form ? form.get('template') : body);
                if (doc.collectionId !== id || typeof doc.author !== 'string' || !doc.author.trim()) {
                    res.writeHead(400); res.end(); return;
                }
                doc.author = doc.author.trim();
                if (!doc.sections?.length || doc.sections.some(s => !s.name?.trim())) {
                    res.writeHead(400); res.end(); return;
                }
                const images = new Map(previewImages.get(id));
                for (const file of form?.getAll('images') || []) images.set('images/'+file.name,file);
                const used = doc.sections.flatMap(s=>s.items.flatMap(i=>i.type==='columns' ? i.cells.flatMap(c=>c.items) : [i]))
                    .filter(i=>i.type==='image').map(i=>i.image);
                if (used.some(path=>!images.has(path))) { res.writeHead(400); res.end(); return; }
                previewImages.set(id,new Map(used.map(path=>[path,images.get(path)])));
                previewTemplates.set(id, doc); res.end(JSON.stringify(doc));
            } catch { res.writeHead(400); res.end(); }
        } else if (!id) {
            res.end(JSON.stringify(Array.from(previewTemplates, ([id,doc]) => ({id,name:doc.name,author:doc.author}))));
        } else if (previewTemplates.has(id)) res.end(JSON.stringify(previewTemplates.get(id)));
        else { res.writeHead(404); res.end(); }
        return;
    }
    if (pathname === '/enhanced-collections') {
        res.setHeader('Content-Type', 'text/html; charset=utf-8');
        const file = 'collections.html';
        res.end(fs.readFileSync(path.join('src/Starbase.Plugin/Modules/EnhancedCollections/Pages', file),'utf8')
            .replace('</head>', css + '<script>' + stub + collectionPreview + '</script></head>')
            .replace('href="#/configurationpage?name=starbase-enhanced-collections"', 'href="/enhanced-collections"')
            .replace('href="#/configurationpage?name=starbase"', 'href="/starbase"'));
        return;
    }
    const image = pathname.match(/^\/Starbase\/Images\/([\w-]+\.png)$/);
    if (image) {
        const file = path.join('src/Starbase.Plugin/Assets', image[1]);
        if (!fs.existsSync(file)) { res.writeHead(404); res.end(); return; }
        res.setHeader('Content-Type', 'image/png');
        res.end(fs.readFileSync(file));
        return;
    }
    if (pathname === '/starbase') {
        res.setHeader('Content-Type', 'text/html; charset=utf-8');
        res.end(fs.readFileSync('src/Starbase.Plugin/Pages/starbase.html', 'utf8')
            .replace('</head>', css + '<script>' + stub + '</script></head>')
            .replace('href="#/configurationpage?name=starbase-dvd-player"', 'href="/"')
            .replace('href="#/configurationpage?name=starbase-enhanced-collections"', 'href="/enhanced-collections"'));
        return;
    }
    if(req.url === '/Starbase/Dvd/Configuration/ActiveSessions') {
        if(req.headers.authorization !== 'MediaBrowser Token="preview-only"') { res.writeHead(401); res.end(); return; }
        res.setHeader('Content-Type','application/json'); res.end(JSON.stringify({sessions:[]})); return;
    }
    const match=req.url.match(/^\/poster\/(\d+)/);
    if(match){if(req.headers.authorization!=='MediaBrowser Token="preview-only"'){res.writeHead(401);res.end();return;}const file=posters[names[+match[1]]];if(file&&fs.existsSync(file)){res.setHeader('Content-Type',file.endsWith('.png')?'image/png':'image/jpeg');res.end(fs.readFileSync(file));return;}res.writeHead(404);res.end();return;}
    res.setHeader('Content-Type','text/html; charset=utf-8');
    res.end(fs.readFileSync(source,'utf8').replace('#/configurationpage?name=starbase','/starbase').replace('</head>',css+'<script>'+stub+'</script></head>').replace('<body>','<body><div id="previewLabel">LOCAL PREVIEW · Fixture data · Production Jellyfin is untouched</div>'));
});
module.exports = server;
if (require.main === module) server.listen(8765,'127.0.0.1',()=>console.log('Preview: http://127.0.0.1:8765/starbase (DVD Player at /)'));
