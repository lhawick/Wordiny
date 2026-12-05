const { test } = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { runInNewContext } = require("node:vm");

const script = readFileSync(join(__dirname, "../Wordiny.Api/wwwroot/timezone/timezone.js"), "utf8");

function openPage({ app, intl = Intl } = {}) {
    const elements = Object.fromEntries(["confirm", "error", "time", "date"].map(id => [id, {
        disabled: true, hidden: true, textContent: "", handlers: {},
        addEventListener(event, callback) { this.handlers[event] = callback; }
    }]));
    const clockTicks = [];
    runInNewContext(script, {
        document: { getElementById: id => elements[id] },
        window: { Telegram: app && { WebApp: app }, setInterval: callback => clockTicks.push(callback) },
        Intl: intl, Date
    });
    return { elements, clockTicks };
}

test("confirmation sends the device IANA zone only after a click", () => {
    const sent = [];
    let ready = false;
    const { elements, clockTicks } = openPage({
        app: { platform: "android", ready: () => { ready = true; }, sendData: data => sent.push(data) }
    });
    assert.equal(ready, true);
    assert.equal(elements.confirm.disabled, false);
    assert.match(elements.time.textContent, /^\d{2}:\d{2}$/);
    assert.ok(elements.date.textContent.length > 0);
    assert.deepEqual(sent, []);
    assert.equal(clockTicks.length, 1);
    clockTicks[0]();
    elements.confirm.handlers.click();
    assert.deepEqual(sent, [Intl.DateTimeFormat().resolvedOptions().timeZone]);
    assert.equal(elements.confirm.disabled, true);
});

test("opening outside Telegram gives instructions and cannot submit", () => {
    for (const app of [undefined, { platform: "unknown", sendData() {} }]) {
        const { elements } = openPage({ app });
        assert.equal(elements.confirm.disabled, true);
        assert.equal(elements.error.hidden, false);
        assert.match(elements.error.textContent, /кнопкой/);
    }
});

test("missing time zone gives a recoverable error without submitting", () => {
    const { elements } = openPage({
        app: { platform: "ios", ready() {}, sendData() { assert.fail("must not submit"); } },
        intl: { DateTimeFormat: () => ({ resolvedOptions: () => ({}) }) }
    });
    assert.equal(elements.confirm.disabled, true);
    assert.equal(elements.error.hidden, false);
    assert.match(elements.error.textContent, /настройки устройства/);
});

test("send failure allows another attempt", () => {
    const { elements } = openPage({
        app: { platform: "ios", ready() {}, sendData() { throw new Error("Unavailable"); } }
    });
    elements.confirm.handlers.click();
    assert.equal(elements.confirm.disabled, false);
    assert.equal(elements.error.hidden, false);
    assert.match(elements.error.textContent, /Попробуй ещё раз/);
});
