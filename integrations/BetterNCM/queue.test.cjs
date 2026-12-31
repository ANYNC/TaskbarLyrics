const test = require("node:test");
const assert = require("node:assert/strict");
const vm = require("node:vm");
const path = require("node:path");
const src = require("node:fs").readFileSync(path.join(__dirname, "TaskbarLyricsQueue/main.js"), "utf8");

// No real client, files, commands, or network requests are used in these tests.
async function execute(options = {}) {
  const rows = (options.ids || ["1","2","3"]).map((id,i) => ({
    id, resourceId:id, track: {id}, resourceType: "track", displayOrder:options.order?.[i] ?? i
  }));
  const favorites = Object.freeze(["1","2","3"]);
  const playlist = Object.freeze(["3","2","1"]);
  if (options.alter) options.alter(rows);
  const actions = [], files = new Map();
  const time = Date.now();
  const req = { nonce:"f".repeat(32), version:1, mode:"play", count:3, id:"2", expires:time+4000, ...options.req };
  files.set("app/request.json", JSON.stringify(req));
  const redux = {
    getState() { return { playingList: { curPlayingList: rows }, favorites, playlist }; },
    dispatch(action) {
      actions.push(action);
      if (action.type === "playingList/removeItemFromCurPlayingListByIds") {
        const [target] = action.payload.removeIds;
        const index = rows.findIndex(row => row.id === target.id && row.resourceId === target.resourceId);
        if (index >= 0) rows.splice(options.wrong ? 0 : index, options.extra ? 2 : 1);
      }
      if (options.reorder) rows.reverse();
    }
  };
  const helper = { app:{ _store:redux, _models:[{namespace:"playingList",effects:{removeItemFromCurPlayingListByIds(){}}}] },
    getStore:redux.getState, getDispatch:() => redux.dispatch };
  let poll;
  const window = { webpackJsonp:[] };
  window.webpackJsonp.push = packet => Object.values(packet[1])[0](null, null, { c:[{ exports:{a:helper} }] });
  const fs = {
    exists: async name => files.has(name),
    readFileText: async name => files.get(name),
    writeFile: async (name,blob) => files.set(name,await blob.text())
  };
  vm.runInNewContext(src, {
    plugin: { pluginPath:"app", onLoad:callback => { poll=callback; } }, betterncm:{fs}, window, Blob,
    setTimeout(callback,ms) { if(ms===400) poll=callback; else callback(); }
  });
  poll();
  await new Promise(resolve => setImmediate(resolve));
  await poll();
  return { actions, rows, favorites, playlist, status:JSON.parse(files.get("app/reply.json") || "{}").status };
}

test("选择现有队列对象且同一请求只执行一次",async () => {
  const r = await execute();
  assert.equal(r.status,"sent");
  assert.equal(r.actions.length,1);
  assert.equal(r.actions[0].type,"playing/playOneTrackInPlayingList");
  assert.equal(r.actions[0].payload.item,r.rows[1]);
  assert.deepEqual(r.rows.map(x=>x.track.id),["1","2","3"]);
});
test("队列变化、重复、过期和无效请求均不切歌",async () => {
  for (const options of [{req:{count:4}},{ids:["2","2","3"]},{req:{id:"8"}},{req:{id:"0"}},
    {req:{expires:1}},{req:{mode:"playing/play"}},{req:{id:"2&4"}},{req:{version:2}}]) {
    assert.equal((await execute(options)).actions.length,0);
  }
});
test("只读检查和顺序变更检测",async () => {
  const probe = await execute({req:{mode:"check"}});
  assert.equal(probe.status,"ready");
  assert.equal(probe.actions.length,0);
  assert.equal((await execute({reorder:true})).status,"changed");
});
const remove = { version:2, mode:"remove", index:1, expected:["1","2","3"] };
test("只移除当前队列的指定单曲，保留原顺序、收藏和原歌单",async () => {
  for (const index of [0,1,2]) {
    const id = remove.expected[index];
    const out = await execute({req:{...remove,id,index}});
    assert.equal(out.status,"removed");
    assert.deepEqual(JSON.parse(JSON.stringify(out.actions)),[{
      type:"playingList/removeItemFromCurPlayingListByIds",
      payload:{removeIds:[{id,resourceId:id}],triggerScene:"playingList"}
    }]);
    assert.deepEqual(out.rows.map(row=>row.id),remove.expected.filter(x=>x!==id));
    assert.deepEqual(out.favorites,["1","2","3"]);
    assert.deepEqual(out.playlist,["3","2","1"]);
  }
});
test("探测移除能力时不发送操作",async () => {
  const out=await execute({req:{...remove,mode:"checkRemove"}});
  assert.equal(out.status,"registered");
  assert.equal(out.actions.length,0);
});
test("旧版本、伪造指令、重复项、同数量换序、失效请求及非歌曲均停止",async () => {
  for (const change of [{req:{version:1}},{req:{mode:"clear"}},{req:{mode:"unlike"}},
    {req:{index:2}},{req:{expires:1}},{req:{expected:null}},{req:{count:2}},
    {ids:["3","2","1"]},{ids:["2","2","3"]},{ids:["1","2","4"]},
    {alter:r=>r[1].resourceType="radio"},{alter:r=>r[1].resourceId="3"},
    {alter:r=>r[1].id="1"},{alter:r=>delete r[1].id}]) {
    const out = await execute({...change,req:{...remove,...change.req}});
    assert.equal(out.actions.length,0);
    assert.notEqual(out.status,"removed");
  }
});
test("误删、多删或其余歌曲移位均不报告成功、不重试",async () => {
  for (const change of [{wrong:true},{extra:true},{reorder:true}]) {
    const out=await execute({...change,req:remove});
    assert.equal(out.status,"unconfirmed");
    assert.equal(out.actions.length,1);
  }
});
test("随机顺序按原始条目标识移除，不修改其他条目的排列",async () => {
  const out=await execute({req:remove,ids:["2","3","1"],order:[1,2,0]});
  assert.equal(out.status,"removed");
  assert.deepEqual(out.rows.map(r=>r.id),["3","1"]);
});

test("队列插件可独立响应握手且不触发播放", async () => {
  const result = await execute({req:{version:3,mode:"ping",count:0,id:null}});
  assert.equal(result.status,"pong");
  assert.deepEqual(result.actions,[]);
  assert.equal((await execute({req:{version:3,mode:"ping",expires:1}})).status,undefined);
});
