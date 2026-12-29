const assert = require('node:assert/strict');
const { chromium } = require('@playwright/test');
const server = require('./config-preview.cjs');

async function run(page, origin) {
    const collectionId = '00000000-0000-4000-8000-000000000001';
    const url = origin + '/Starbase/EnhancedCollections/Templates/' + collectionId;
    const id = n => '00000000-0000-4000-9000-' + String(n).padStart(12,'0');
    const ref = n => ({itemId:id(n), name:'Film ' + n});
    const grid = (...numbers) => ({type:'media-grid',titles:numbers.map(ref)});
    const heading = text => ({type:'heading1',text});
    const saved = async () => (await page.request.get(url)).json();
    const seed = async sections => {
        const result = await page.request.put(url,{data:{collectionId,name:'Cinema classics',author:'Test',
            artworkView:'Poster',sections}});
        assert.equal(result.status(),200);
    };
    const modal = page.locator('.collection-editor');
    const editor = modal.frameLocator('iframe');
    const open = () => page.getByRole('button',{name:'Customize Cinema classics'}).click();
    const close = () => modal.getByRole('button',{name:'Close',exact:true}).click();
    const save = async () => {
        await editor.getByRole('button',{name:'Save',exact:true}).click();
        await editor.getByText('Collection saved.',{exact:true}).waitFor();
    };
    const keep = async () => {
        const button = modal.getByRole('button',{name:'Keep editing'});
        await button.waitFor();
        assert.ok(await button.evaluate(el => el === document.activeElement));
        await button.click();
    };
    await page.goto(origin + '/starbase');
    await page.getByRole('link',{name:'Enhanced Collections'}).click();
    await page.evaluate(() => {
        const originalUrl = ApiClient.getUrl, originalGet = ApiClient.getJSON;
        ApiClient.getUrl = (path,options) => options?.parentId ? '/members?' + options.startIndex : originalUrl(path,options);
        ApiClient.getJSON = async path => {
            if (!path.startsWith('/members?')) return originalGet(path);
            const start = Number(path.split('?')[1]);
            const numbers = window.testMembers.slice(start,start+2);
            return {TotalRecordCount:window.testMembers.length,
                Items:(window.failSecondPage && start > 0 ? [] : numbers).map(n=>({
                    Id:'00000000000040009000'+String(n).padStart(12,'0'),Name:'Film '+n}))};
        };
    });
    const members = numbers => page.evaluate(list => { window.testMembers = list; },numbers);
    await seed([{name:'Curated',items:[{type:'columns',layout:'1:1',cells:[{items:[grid(2,1)]},{items:[grid(7)]}]}]}]);
    await members([1,9,3,2]);
    await page.evaluate(() => { window.failSecondPage = true; });
    await open();
    await modal.getByRole('button',{name:'Retry'}).waitFor();
    assert.equal(await modal.locator('iframe').count(),0);
    assert.equal((await saved()).sections.length,1);
    await page.evaluate(() => { window.failSecondPage = false; });
    await modal.getByRole('button',{name:'Retry'}).click();
    await editor.getByText('Newly Added Items',{exact:true}).first().waitFor();
    await close(); await keep();
    await page.keyboard.press('Escape'); await keep();
    await page.goBack(); await keep();
    // The Jellyfin header lives outside the modal. Dispatch the shell's header action.
    await page.evaluate(() => {
        const button = document.createElement('button');
        button.className = 'headerBackButton';
        document.body.append(button); button.click(); button.remove();
    });
    await keep();
    await save(); await close();
    let sections = (await saved()).sections;
    const nested = sections[0].items[0].cells;
    assert.deepEqual(nested[0].items[0].titles.map(t=>t.itemId),[id(2),id(1)]);
    assert.deepEqual(nested[1].items[0].titles,[]);
    assert.deepEqual(sections[1].items[1].titles.map(t=>t.itemId),[id(3),id(9)]);
    sections[1].name = '  newly ADDED items ';
    sections[1].items[0].text = 'Editable heading';
    sections.push({name:'Newly Added Items',items:[grid()]});
    await seed(sections);
    await members([2,3,1,9,4]);
    await open(); await save(); await close();
    sections = (await saved()).sections;
    assert.equal(sections.length,3);
    assert.equal(sections[1].items[0].text,'Editable heading');
    assert.deepEqual(sections[1].items[1].titles.map(t=>t.itemId),[id(3),id(9),id(4)]);
    assert.deepEqual(sections[2].items[0].titles,[]);
    sections[1].name = 'Curated additions';
    sections[2].items = [heading('Keep this heading')];
    await seed(sections);
    await members([1,2,3,4,5,9]);
    await open(); await save(); await close();
    sections = (await saved()).sections;
    assert.deepEqual(sections[2].items[1].titles.map(t=>t.itemId),[id(5)]);
    sections[2].name = 'More curated titles';
    await seed(sections);
    await members([1,2,3,4,5,6,9]);
    await open(); await save(); await close();
    assert.equal((await saved()).sections[3].name,'Newly Added Items');
    await open();
    await editor.getByRole('button',{name:'Save',exact:true}).waitFor();
    await close(); // Same members after save: no discard prompt.
    await members([]);
    await open();
    await editor.getByText(/7 removed/).first().waitFor();
    await page.evaluate(() => history.back());
    await modal.getByRole('button',{name:'Discard changes'}).click();
    await page.waitForURL(origin + '/starbase');
    assert.equal((await saved()).sections[3].items[1].titles.length,1);
}

(async () => {
    await new Promise(resolve => server.listen(0,'127.0.0.1',resolve));
    const browser = await chromium.launch({channel:'msedge'});
    try {
        await run(await browser.newPage(),'http://127.0.0.1:'+server.address().port);
        console.log('PASS collection reconciliation, pagination, explicit save, and guarded navigation');
    } finally { await browser.close(); server.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
