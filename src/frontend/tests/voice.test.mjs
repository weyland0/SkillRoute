import { test } from "node:test";
import assert from "node:assert/strict";
import { chromium } from "playwright";
const baseURL = process.env.SKILLROUTE_E2E_URL;
test(
  "Voice: mocked microphone, shared Send, Russian playback, cleanup and fallback",
  { skip: !baseURL, timeout: 120000 },
  async (t) => {
    assert.ok(["localhost", "127.0.0.1"].includes(new URL(baseURL).hostname));
    const browser = await chromium.launch({
      channel: process.env.SKILLROUTE_E2E_BROWSER || "chrome",
      headless: true,
    });
    const manager = await browser.newContext({
      baseURL,
      ignoreHTTPSErrors: true,
    });
    const employee = await browser.newContext({
      baseURL,
      ignoreHTTPSErrors: true,
    });
    // Container fixture only. Browser APIs are mocked; no hardware microphone or audio output.
    await employee.addInitScript(() => {
      const state = (window.__voice = {
        permissionCalls: 0,
        stopped: 0,
        denied: false,
        noDevice: false,
        busy: false,
        pendingPermission: false,
        resolvePermission: null,
        short: false,
        big: false,
        speaks: [],
        cancels: 0,
        voices: true,
      });
      const bytes = () => {
        const head = [
          ...new TextEncoder().encode("OpusHead"),
          1,
          1,
          0,
          0,
          0x80,
          0xbb,
          0,
          0,
          0,
          0,
          0,
        ];
        const page = (body, sequence, granule, flags) => {
          const h = new Uint8Array(28);
          h.set(new TextEncoder().encode("OggS"));
          h[5] = flags;
          const view = new DataView(h.buffer);
          view.setBigUint64(6, BigInt(granule), true);
          view.setUint32(14, 1, true);
          view.setUint32(18, sequence, true);
          h[26] = 1;
          h[27] = body.length;
          return [...h, ...body];
        };
        return new Uint8Array([
          ...page(head, 0, 0, 2),
          ...page([0xf8, 0xff, 0xfe], 1, 48000, 4),
        ]);
      };
      function stream() {
        const track = {
          onended: null,
          stop() {
            state.stopped++;
          },
        };
        return { getTracks: () => [track], getAudioTracks: () => [track] };
      }
      Object.defineProperty(navigator, "mediaDevices", {
        configurable: true,
        value: {
          getUserMedia: async () => {
            state.permissionCalls++;
            if (state.denied)
              throw new DOMException("denied", "NotAllowedError");
            if (state.noDevice)
              throw new DOMException("missing", "NotFoundError");
            if (state.busy) throw new DOMException("busy", "NotReadableError");
            if (state.pendingPermission)
              return await new Promise(
                (resolve) =>
                  (state.resolvePermission = () => resolve(stream())),
              );
            return stream();
          },
        },
      });
      class Recorder {
        static isTypeSupported(type) {
          return type === "audio/ogg;codecs=opus";
        }
        constructor(stream, options) {
          this.stream = stream;
          this.mimeType = options.mimeType;
          this.state = "inactive";
          state.recorder = this;
        }
        start() {
          this.state = "recording";
        }
        stop() {
          if (this.state === "inactive") return;
          this.state = "inactive";
          queueMicrotask(() => {
            this.ondataavailable?.({
              data: new Blob(
                state.short
                  ? []
                  : [state.big ? new Uint8Array(11 * 1024 * 1024) : bytes()],
                { type: "audio/ogg" },
              ),
            });
            this.onstop?.();
          });
        }
      }
      window.MediaRecorder = Recorder;
      const speech = new EventTarget();
      speech.speaking = false;
      speech.getVoices = () =>
        state.voices
          ? [
              { name: "Русский тестовый", lang: "ru-RU", voiceURI: "ru-test" },
              { name: "Другой русский", lang: "ru", voiceURI: "ru-other" },
              { name: "English", lang: "en-US", voiceURI: "en" },
            ]
          : [{ name: "English", lang: "en-US", voiceURI: "en" }];
      speech.speak = (u) => {
        if (state.speechFailure) throw new Error("Synthetic speech error");
        state.speaks.push({
          text: u.text,
          lang: u.lang,
          voice: u.voice?.voiceURI,
          rate: u.rate,
        });
        speech.speaking = true;
        state.utterance = u;
      };
      speech.cancel = () => {
        state.cancels++;
        speech.speaking = false;
      };
      Object.defineProperty(window, "speechSynthesis", {
        configurable: true,
        value: speech,
      });
      window.SpeechSynthesisUtterance = class {
        constructor(text) {
          this.text = text;
        }
      };
    });
    const p = await employee.newPage();
    p.setDefaultTimeout(10000);
    const errors = [];
    p.on("pageerror", (e) => errors.push(e.message));
    async function write(c, path, data) {
      const csrf = await (await c.request.get("/api/auth/csrf-token")).json();
      const r = await c.request.post("/api" + path, {
        data,
        headers: { "X-CSRF-Token": csrf.csrfToken },
      });
      assert.ok(r.ok(), path + ":" + r.status());
      return r.json();
    }
    async function click(name) {
      await p.getByRole("button", { name, exact: true }).click();
    }
    let failure;
    async function step(name, fn) {
      await t.test(name, async () => {
        try {
          await fn();
        } catch (e) {
          failure = e;
          throw e;
        }
      });
      if (failure) throw failure;
    }
    let session;
    async function record() {
      await click("Начать запись");
      await p.getByText("● Идёт запись:", { exact: false }).waitFor();
      await p.waitForTimeout(600);
      await click("Остановить запись");
    }
    try {
      const password = "Example!Password945";
      const email = `voice-manager-${crypto.randomUUID()}@example.test`;
      await write(manager, "/auth/register", {
        organizationName: "Voice tests",
        firstName: "Manager",
        lastName: "Test",
        email,
        password,
      });
      await write(manager, "/auth/login", { email, password });
      const learnerEmail = `voice-employee-${crypto.randomUUID()}@example.test`;
      const created = await write(manager, "/employees", {
        firstName: "Voice",
        lastName: "Employee",
        email: learnerEmail,
      });
      await write(employee, "/auth/login", {
        email: learnerEmail,
        password: created.temporaryPassword,
      });
      await write(employee, "/auth/change-password", {
        currentPassword: created.temporaryPassword,
        newPassword: password,
      });
      const scenario = await write(manager, "/simulator/scenarios", {
        documentIds: [],
        title: "Голосовой клиент",
        description: "CRM",
        employeeGoal: "Выяснить задачу",
        customerRole: "Директор",
        customerBehavior: "Скепсис",
        customerNeeds: "Автоматизация",
        situation: "Выбирает CRM",
        objections: ["Дорого"],
        openingMessage: "Здравствуйте",
      });
      await write(manager, `/simulator/scenarios/${scenario.id}/activate`, {
        version: 1,
      });
      session = await write(employee, "/simulator/sessions", {
        scenarioId: scenario.id,
        requestId: crypto.randomUUID(),
      });
      await step(
        "voice starts only by explicit click, history is not spoken on load",
        async () => {
          await p.goto("/simulator/sessions/" + session.id);
          await p
            .getByRole("heading", { name: "Голосовой клиент", exact: true })
            .waitFor();
          await click("Голос");
          await p
            .getByText("Тестовое распознавание", { exact: false })
            .waitFor();
          assert.equal(
            await p.evaluate(() => window.__voice.permissionCalls),
            0,
          );
          assert.equal(await p.evaluate(() => window.__voice.speaks.length), 0);
        },
      );
      await step(
        "automatic transcript uses Send once and speaks only the new Russian answer",
        async () => {
          await record();
          await p.locator(".simulation-bubble").nth(2).waitFor();
          assert.equal(await p.evaluate(() => window.__voice.speaks.length), 1);
          assert.equal(
            await p.evaluate(() => window.__voice.speaks[0].lang),
            "ru-RU",
          );
          assert.equal(
            await p.evaluate(() => window.__voice.speaks[0].voice),
            "ru-test",
          );
          assert.ok((await p.evaluate(() => window.__voice.stopped)) > 0);
          await click("Остановить озвучивание");
        },
      );
      await step(
        "manual replay chooses Russian voice and speed, without overlapping queues",
        async () => {
          await p
            .getByLabel("Русский голос", { exact: true })
            .selectOption("ru-other");
          await p.getByLabel("Скорость речи").selectOption("1.2");
          await p
            .getByRole("button", {
              name: "Прослушать сообщение #3",
              exact: true,
            })
            .click();
          assert.equal(
            await p.evaluate(() => window.__voice.speaks.at(-1).voice),
            "ru-other",
          );
          assert.equal(
            await p.evaluate(() => window.__voice.speaks.at(-1).rate),
            1.2,
          );
          await click("Остановить озвучивание");
          await p.evaluate(() => (window.__voice.speechFailure = true));
          await p
            .getByRole("button", {
              name: "Прослушать сообщение #3",
              exact: true,
            })
            .click();
          await p
            .getByText("Не удалось озвучить ответ.", { exact: false })
            .waitFor();
          await p.evaluate(() => (window.__voice.speechFailure = false));
        },
      );
      await step(
        "confirmation allows editing before using the same Send API",
        async () => {
          await p.getByLabel("Подтверждать текст перед отправкой").check();
          await record();
          await p
            .getByLabel("Ваше сообщение")
            .fill("Исправленная голосовая реплика");
          assert.equal(await p.locator(".simulation-bubble").count(), 3);
          await click("Отправить сообщение");
          await p.locator(".simulation-bubble").nth(4).waitFor();
          await click("Остановить озвучивание");
        },
      );
      await step(
        "record cancellation and mode switch free the microphone without another message",
        async () => {
          await click("Начать запись");
          await p.getByText("● Идёт запись:", { exact: false }).waitFor();
          await click("Отменить запись");
          await click("Начать запись");
          await p.getByText("● Идёт запись:", { exact: false }).waitFor();
          await click("Текст");
          assert.equal(await p.locator(".simulation-bubble").count(), 5);
          assert.ok((await p.evaluate(() => window.__voice.stopped)) >= 4);
          await click("Голос");
        },
      );
      await step(
        "permission, missing or busy device, empty and oversized audio retain text fallback",
        async () => {
          for (const field of ["denied", "noDevice", "busy"]) {
            await p.evaluate((f) => (window.__voice[f] = true), field);
            await click("Начать запись");
            await p.getByRole("alert").last().waitFor();
            await p.evaluate((f) => (window.__voice[f] = false), field);
          }
          await p.evaluate(() => (window.__voice.short = true));
          await record();
          await p
            .getByText("Запись слишком короткая, пустая или слишком большая.", {
              exact: false,
            })
            .waitFor();
          await p.evaluate(() => {
            window.__voice.short = false;
            window.__voice.big = true;
          });
          await record();
          await p.getByRole("alert").last().waitFor();
          await p.evaluate(() => (window.__voice.big = false));
          assert.equal(await p.locator(".simulation-bubble").count(), 5);
        },
      );
      await step(
        "speech provider failure creates no turn, text still works",
        async () => {
          await p.route(
            "**/api/simulator/sessions/*/transcriptions",
            (route) =>
              route.fulfill({
                status: 429,
                contentType: "application/problem+json",
                body: JSON.stringify({ code: "ai_rate_limited" }),
              }),
            { times: 1 },
          );
          await record();
          await p
            .getByText("Достигнут лимит GroqCloud.", { exact: false })
            .waitFor();
          assert.equal(await p.locator(".simulation-bubble").count(), 5);
          await click("Текст");
          await p
            .getByLabel("Ваше сообщение")
            .fill("Продолжим текстом после ошибки");
          await click("Отправить сообщение");
          await p.locator(".simulation-bubble").nth(6).waitFor();
        },
      );
      await step(
        "no Russian voice never falls back to English; reload does not replay history",
        async () => {
          await p.evaluate(() => {
            window.__voice.voices = false;
            window.speechSynthesis.dispatchEvent(new Event("voiceschanged"));
          });
          await p
            .getByText("Русская озвучка недоступна.", { exact: false })
            .waitFor();
          assert.equal(
            await p
              .getByRole("button", {
                name: "Прослушать сообщение #7",
                exact: true,
              })
              .isEnabled(),
            false,
          );
          await p.reload();
          await p.locator(".simulation-bubble").nth(6).waitFor();
          assert.equal(await p.evaluate(() => window.__voice.speaks.length), 0);
          assert.equal(
            await p.evaluate(() => window.__voice.permissionCalls),
            0,
          );
        },
      );
      await step(
        "duration limit automatically stops, unsupported recorder and transcription cancellation remain safe",
        async () => {
          await p.route(
            "**/api/simulator/voice-settings",
            async (route) => {
              const response = await route.fetch();
              const settings = await response.json();
              await route.fulfill({
                response,
                json: { ...settings, maxSeconds: 0.7 },
              });
            },
            { times: 1 },
          );
          await p.reload();
          await p.locator(".simulation-bubble").nth(6).waitFor();
          await click("Голос");
          await p.getByLabel("Подтверждать текст перед отправкой").check();
          await click("Начать запись");
          await p.getByLabel("Ваше сообщение").waitFor();
          await p.waitForFunction(() => window.__voice.stopped > 0);
          await p.waitForFunction(
            () => document.querySelector("textarea")?.value.length > 0,
          );
          await p.getByLabel("Ваше сообщение").fill("");
          assert.equal(await p.locator(".simulation-bubble").count(), 7);
          await p.reload();
          await p.locator(".simulation-bubble").nth(6).waitFor();
          await click("Голос");
          await p.evaluate(() => (MediaRecorder.isTypeSupported = () => false));
          await click("Начать запись");
          await p
            .getByText("Браузер не поддерживает совместимый формат записи.", {
              exact: false,
            })
            .waitFor();
          await p.evaluate(
            () =>
              (MediaRecorder.isTypeSupported = (type) =>
                type === "audio/ogg;codecs=opus"),
          );
          let release;
          const blocked = new Promise((resolve) => (release = resolve));
          await p.route(
            "**/api/simulator/sessions/*/transcriptions",
            async (route) => {
              await blocked;
              await route
                .fulfill({
                  status: 503,
                  contentType: "application/problem+json",
                  body: JSON.stringify({ code: "ai_unavailable" }),
                })
                .catch(() => {});
            },
            { times: 1 },
          );
          await record();
          await p.getByText("Распознаём вашу речь…", { exact: true }).waitFor();
          await click("Текст");
          release();
          await p.waitForTimeout(100);
          assert.equal(await p.locator(".simulation-bubble").count(), 7);
        },
      );
      await step(
        "leaving during permission request stops late streams and cancels speech",
        async () => {
          await click("Голос");
          await p.evaluate(() => (window.__voice.pendingPermission = true));
          await click("Начать запись");
          await p.getByText("Ожидаем разрешение на микрофон…").waitFor();
          p.once("dialog", (d) => d.accept());
          await p
            .getByRole("link", { name: "Профиль", exact: true })
            .first()
            .click();
          await p
            .getByRole("heading", { name: "Профиль", exact: true })
            .waitFor();
          await p.evaluate(() => window.__voice.resolvePermission());
          await p.waitForTimeout(100);
          assert.ok((await p.evaluate(() => window.__voice.stopped)) > 0);
        },
      );
      await step(
        "combined text transcript is graded and retained after fresh login",
        async () => {
          await p.goto("/simulator/sessions/" + session.id);
          await p.locator(".simulation-bubble").nth(6).waitFor();
          await click("Завершить переговоры");
          await click("Подтвердить завершение");
          await p
            .getByRole("heading", { name: "Оценка переговоров: 60%" })
            .waitFor();
          await click("Выйти");
          await p.waitForURL("**/login");
          await p.getByLabel("Email", { exact: true }).fill(learnerEmail);
          await p.getByLabel("Пароль", { exact: true }).fill(password);
          await click("Войти");
          await p.waitForURL("**/");
          await p.goto("/simulator/sessions/" + session.id);
          await p
            .getByText("Исправленная голосовая реплика", { exact: true })
            .waitFor();
          assert.equal(await p.locator(".simulation-bubble").count(), 7);
          assert.deepEqual(errors, []);
        },
      );
    } finally {
      await manager.close();
      await employee.close();
      await browser.close();
    }
  },
);
