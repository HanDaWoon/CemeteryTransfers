import assert from "node:assert/strict";

let locale = "ko-KR", selected = { index: 12, version: 2 };
let previousRoot, open;
let data = { site: 12, version: 2, capacity: 1000, used: 950, stored: 950, needed: 0, state: "ready" };
const subscriptions = [], calls = [];
globalThis.window = {
    React: {
        createElement(type, props, ...children) {
            const { key, ...rest } = props || {};
            return { type, key, props: rest, children };
        },
        useState(initial) {
            assert.equal(initial, false);
            open ??= initial;
            return [open, v => { open = v; }];
        }
    },
    "cs2/api": {
        bindValue: (group, key) => group + "." + key,
        useValue(key) {
            subscriptions.push(key);
            if (key === "selectedInfo.selectedEntity") return selected;
            if (key === "app.activeLocale") return locale;
            assert.equal(key, "CemeteryTransfers.status");
            return data;
        },
        trigger(...args) { calls.push(args); }
    },
    "cs2/l10n": { LocalizedEntityName: ({ value }) => value }
};
const { default: register, hasCSS } = await import("./dist/CemeteryTransfers/CemeteryTransfers.mjs");
assert.equal(hasCSS, true);
const other = () => null;
const sections = { "CivicServiceTraffic.RequestStatusSection": other };
register({ extend(path, key, extend) {
    assert.ok(path.endsWith("selected-info-sections.tsx"));
    assert.equal(key, "selectedInfoSectionComponents");
    assert.equal(extend(sections), sections);
} });
assert.equal(sections["CivicServiceTraffic.RequestStatusSection"], other);
const section = sections["CemeteryTransfers.TransferStatusSection"];
function flatten(node) {
    if (!node || typeof node !== "object") return [node];
    if (typeof node.type === "function") return flatten(node.type(node.props));
    return [node, ...node.children.flatMap(flatten)];
}
function view() {
    // React remounts the stateful root when its type or key changes.
    const root = section();
    if (!root || root.type !== previousRoot?.type || root.key !== previousRoot?.key) open = undefined;
    previousRoot = root;
    return flatten(root);
}
const text = () => view().filter(x => typeof x === "string" && x.length).join(" ");
const get = name => view().find(x => x?.props?.className === "cemt-" + name);
function expectCollapsed() {
    subscriptions.length = 0;
    const header = get("header");
    assert.equal(header.props["aria-expanded"], false);
    assert.equal(header.children[1].children[0], "+");
    assert.equal(get("follow"), undefined);
    assert.ok(!subscriptions.includes("CemeteryTransfers.status"));
}
function expand() {
    expectCollapsed();
    get("header").props.onClick();
    assert.equal(get("header").props["aria-expanded"], true);
    assert.ok(subscriptions.includes("CemeteryTransfers.status"));
}
expand();
assert.match(text(), /빈자리 50자리 · 5%/);
assert.doesNotMatch(text(), /확보까지/);
selected = { ...selected };
data = { ...data, capacity: 10000, used: 9501, stored: 9500, needed: 1, state: "waiting" };
assert.match(text(), /499자리 · 4.99% 장기 안치 9,500구 여유 5% 확보까지 1구/);
data = { ...data, capacity: 1500, used: 1523, stored: 1523, needed: 98, state: "returning",
    crematorium: "East", load: 1, vehicle: { name: "H-7", index: 89, version: 4 },
    retryCrematorium: "West", retryMinutes: 101, failure: "", failedReturning: true };
assert.match(text(), /1,523 \/ 1,500 정원 초과 23구 여유 5% 확보까지 98구/);
assert.match(text(), /화장터로 복귀 중.*담당 화장터 East 이송 중 1구 영구차 H-7/);
assert.match(text(), /재시도 대기 West 재시도 가능 게임 시간 101분 후/);
assert.doesNotMatch(text(), /복귀 중단|수거 중단/);
assert.equal(get("fill").props.style.width, "100%");
data.homeIndex = 103;
data.retryIndex = 807;
assert.match(text(), /East\s+#103.*H-7\s+#89.*West\s+#807/);
get("follow").props.onClick();
assert.deepEqual(calls, [["CemeteryTransfers", "follow", 12, 2, 89, 4]]);
data.failure = "pathfinding failed";
assert.match(text(), /복귀 중단 경로 탐색 실패/);
data.state = "dispatching";
assert.match(text(), /출차 대기.*담당 화장터 East.*수거 예정 최대 1구/);
assert.equal(get("follow"), undefined);
data.state = "outbound";
data.load = 4;
assert.match(text(), /수거 예정 최대 4구/);
locale = "en-US";
assert.equal(get("header").props["aria-expanded"], true);
assert.match(text(), /Pickup Up to 4.*Follow hearse.*Return stopped No route found/);
for (const lang of ["en-US", "de-DE", "ko-KR", "ko_kr"]) {
    locale = lang;
    const korean = lang.startsWith("ko");
    const states = new Set(), failures = new Set();
    for (const code of ["ready","inactive","noRoad","noEfficiency","noStored","waiting","noHome",
        "district","cooldown","noVehicle","dispatching","outbound","returning"]) {
        data.state = code;
        const value = get("state").children[0];
        assert.equal(/[가-힣]/.test(value), korean);
        states.add(value);
    }
    assert.equal(states.size, 13);
    for (const reason of ["vehicle unavailable","vehicle owner changed","pathfinding failed",
        "vehicle target changed","dispatch buffer unavailable","native dispatch","hearse state changed","trip timed out"]) {
        data.failure = reason;
        const value = view().filter(x => x?.props?.className === "cemt-value").at(-2).children[0];
        assert.equal(/[가-힣]/.test(value), korean);
        failures.add(value);
    }
    assert.equal(failures.size, 8);
}
data.state = "noHome";
data.retryMinutes = 0;
assert.doesNotMatch(text(), /H-7|East|West|재시도|따라가기/);
selected = { index: 12, version: 3 };
expand();
assert.match(text(), /정보 확인 중/);
assert.doesNotMatch(text(), /1,523/);
data = { ...data, version: 3 };
assert.match(text(), /1,523/);
selected = { index: 22, version: 3 };
expand();
assert.match(text(), /정보 확인 중/);
assert.doesNotMatch(text(), /1,523/);
get("header").props.onClick();
expectCollapsed();
expand();
selected = { index: 12, version: 2 };
data = { ...data, version: 2 };
expand();
assert.match(text(), /1,523/);
selected = null;
assert.deepEqual(view(), [null]);
selected = { index: 12, version: 2 };
expectCollapsed();
console.log("Passed default collapse, selection resets, lazy subscription, 13 transfer states, 8 failure reasons, language switches, overcapacity, retry, tracking and stale selection checks.");
