/*!
 * Cities: Skylines II UI Module
 *
 * Id: CemeteryTransfers
 * Author: CemeteryTransfers
 * Version: 1.4.1
 * Dependencies:
 */
const { createElement: h, useState } = window.React;
const { bindValue, useValue, trigger } = window["cs2/api"];
const { LocalizedEntityName } = window["cs2/l10n"];
const snapshot = bindValue("CemeteryTransfers", "status", null);
const selected = bindValue("selectedInfo", "selectedEntity", null);
const locale = bindValue("app", "activeLocale", "en-US");

const ko = {
    title: "공동묘지 이송", loading: "이송 정보 확인 중", occupancy: "사용 중", free: "빈자리", excess: "정원 초과",
    stored: "장기 안치", target: "여유 5% 확보까지", spaces: n => n + "자리", units: n => n + "구",
    home: "담당 화장터", hearse: "영구차", outbound: "수거 예정", returning: "이송 중",
    max: n => "최대 " + n + "구", follow: "영구차 따라가기", retry: "재시도 대기", retryIn: "재시도 가능",
    time: n => "게임 시간 " + n + "분 후", pickupLeg: "수거 중단", returnLeg: "복귀 중단",
    previous: "직전 배차 확인", fallback: "이송 중단",
    states: {
        ready: "빈자리 5% 이상 · 이송 불필요", inactive: "공동묘지 운영 중지",
        noRoad: "연결된 도로 없음", noEfficiency: "공동묘지 운영 효율 부족", noStored: "이송할 장기 안치분 없음",
        waiting: "다음 배차 확인 대기", noHome: "배차 가능한 화장터 없음", district: "가용 화장터의 담당 구역 밖",
        cooldown: "해당 화장터 재시도 대기", noVehicle: "영구차 출차 실패",
        dispatching: "영구차 배정 완료 · 출차 대기", outbound: "영구차가 공동묘지로 이동 중", returning: "화장터로 복귀 중"
    },
    failures: {
        "vehicle unavailable": "차량 사용 불가", "vehicle owner changed": "차량 소속 변경",
        "pathfinding failed": "경로 탐색 실패", "vehicle target changed": "목적지 변경",
        "dispatch buffer unavailable": "배차 정보 없음", "native dispatch": "일반 출동에 재배정",
        "hearse state changed": "영구차 상태 변경", "trip timed out": "이송 시간 초과"
    }
};
const en = {
    title: "Cemetery transfers", loading: "Checking transfers", occupancy: "In use", free: "Free space", excess: "Over capacity",
    stored: "Long-term burials", target: "To reach 5% free", spaces: n => n, units: n => n,
    home: "Crematorium", hearse: "Hearse", outbound: "Pickup", returning: "In transit",
    max: n => "Up to " + n, follow: "Follow hearse", retry: "Retry on hold", retryIn: "Eligible again",
    time: n => "In " + n + (n === 1 ? " city minute" : " city minutes"),
    pickupLeg: "Pickup stopped", returnLeg: "Return stopped", previous: "Last dispatch check", fallback: "Trip interrupted",
    states: {
        ready: "At least 5% free · No transfer needed", inactive: "Cemetery switched off",
        noRoad: "No road connection", noEfficiency: "Cemetery has no operating efficiency",
        noStored: "No long-term burials to move", waiting: "Awaiting dispatch check",
        noHome: "No crematorium available", district: "Outside available service districts",
        cooldown: "Waiting to retry this crematorium", noVehicle: "Could not send a hearse",
        dispatching: "Hearse assigned · Awaiting departure", outbound: "Hearse heading to cemetery", returning: "Returning to crematorium"
    },
    failures: {
        "vehicle unavailable": "Vehicle unavailable", "vehicle owner changed": "Vehicle owner changed",
        "pathfinding failed": "No route found", "vehicle target changed": "Destination changed",
        "dispatch buffer unavailable": "Dispatch data missing", "native dispatch": "Reassigned to a service call",
        "hearse state changed": "Hearse status changed", "trip timed out": "Trip timed out"
    }
};

function number(n) { return String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ","); }
function freePercent(free, capacity) {
    // Do not round 4.99% up to the 5% dispatch boundary.
    if (free > 0 && free * 10000 < capacity) return "<0.01%";
    return (Math.floor(free * 10000 / capacity) / 100) + "%";
}
// Stock facilities often share a name, even when each is on a different trip.
function named(value, index) {
    return h("span", null, h(LocalizedEntityName, { value }), index > 0 ? " #" + index : null);
}
function field(label, value) {
    return h("div", { className: "cemt-field" }, h("span", { className: "cemt-label" }, label),
        h("span", { className: "cemt-value" }, value));
}

function StatusBody({ site, t }) {
    const s = useValue(snapshot);
    if (!s || s.site !== site.index || s.version !== site.version || !(s.capacity > 0))
        return h("span", { className: "cemt-label" }, t.loading);

    const free = Math.max(0, s.capacity - s.used);
    const assigned = s.state === "dispatching" || s.state === "outbound" || s.state === "returning";
    const previous = ["noHome", "district", "cooldown", "noVehicle"].includes(s.state);
    const state = t.states[s.state] || t.states.waiting;
    const tone = assigned ? "moving" : s.state === "ready" ? "ready" : "waiting";
    const v = s.state === "dispatching" ? null : s.vehicle;
    return h("div", { className: "cemt-body cemt-" + tone },
        previous && h("span", { className: "cemt-note" }, t.previous),
        h("strong", { className: "cemt-state" }, state),
        h("div", { className: "cemt-meter", "aria-hidden": true },
            h("div", { className: "cemt-fill", style: { width: Math.max(0, Math.min(100, 100 * s.used / s.capacity)) + "%" } }),
            h("div", { className: "cemt-threshold" })),
        field(t.occupancy, number(s.used) + " / " + number(s.capacity)),
        s.used > s.capacity ? field(t.excess, t.units(number(s.used - s.capacity)))
            : field(t.free, t.spaces(number(free)) + " · " + freePercent(free, s.capacity)),
        s.used !== s.stored && field(t.stored, t.units(number(s.stored))),
        s.needed > 0 && field(t.target, t.units(number(s.needed))),
        assigned && h("div", { className: "cemt-group" },
            s.crematorium && field(t.home, named(s.crematorium, s.homeIndex)),
            s.state === "returning" ? field(t.returning, t.units(number(s.load))) : field(t.outbound, t.max(number(s.load))),
            v && v.name && field(t.hearse, named(v.name, v.index)),
            v && h("button", { type: "button", className: "cemt-follow",
                onClick: () => trigger("CemeteryTransfers", "follow", site.index, site.version, v.index, v.version) }, t.follow)),
        s.retryMinutes > 0 && h("div", { className: "cemt-group" },
            field(t.retry, s.retryCrematorium ? named(s.retryCrematorium, s.retryIndex) : "—"),
            s.failure && field(s.failedReturning ? t.returnLeg : t.pickupLeg, t.failures[s.failure] || t.fallback),
            field(t.retryIn, t.time(s.retryMinutes))));
}

function TransferStatus() {
    const site = useValue(selected);
    if (!site || !site.index) return null;
    return h(TransferSection, { key: site.index + "-" + site.version, site });
}

function TransferSection({ site }) {
    const [open, setOpen] = useState(false);
    const t = /^ko(?:[-_]|$)/i.test(useValue(locale)) ? ko : en;
    return h("section", { className: "cemt-section", "aria-label": t.title },
        h("button", { type: "button", className: "cemt-header", "aria-expanded": open, onClick: () => setOpen(!open) },
            h("strong", null, t.title), h("span", { "aria-hidden": true }, open ? "−" : "+")),
        open && h(StatusBody, { site, t }));
}

export default function register(registry) {
    registry.extend("game-ui/game/components/selected-info-panel/selected-info-sections/selected-info-sections.tsx",
        "selectedInfoSectionComponents", sections => {
            sections["CemeteryTransfers.TransferStatusSection"] = TransferStatus;
            return sections;
        });
}
export const hasCSS = true;
