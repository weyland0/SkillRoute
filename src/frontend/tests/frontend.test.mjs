import { test } from "node:test";
import assert from "node:assert/strict";
import { chromium } from "playwright";
import { readFile } from "node:fs/promises";
import ts from "typescript";

// Transport contract tests run without a server or an AI provider.
test("API: shared reads, independent cancellation, fresh reads and auth boundary", async () => {
  const source = await readFile(
    new URL("../src/shared/api.ts", import.meta.url),
    "utf8",
  );
  const js = ts.transpileModule(source, {
    compilerOptions: {
      target: ts.ScriptTarget.ES2022,
      module: ts.ModuleKind.ES2022,
    },
  }).outputText;
  const { request } = await import(
    "data:text/javascript;base64," + Buffer.from(js).toString("base64")
  );
  const original = globalThis.fetch;
  const pending = [];
  globalThis.fetch = (url, options) =>
    new Promise((resolve, reject) => {
      pending.push({ url, options, resolve });
      options.signal?.addEventListener(
        "abort",
        () => reject(new DOMException("Aborted", "AbortError")),
        { once: true },
      );
    });
  try {
    const controller = new AbortController();
    const first = request("/same", "GET", undefined, {
      signal: controller.signal,
    });
    const second = request("/same");
    assert.equal(pending.length, 1);
    const rejected = assert.rejects(first, { name: "AbortError" });
    controller.abort();
    await rejected;
    assert.equal(pending[0].options.signal.aborted, false);
    pending[0].resolve(Response.json({ items: [1] }));
    assert.deepEqual(await second, { items: [1] });
    const fresh = request("/same");
    assert.equal(pending.length, 2);
    const aborted = assert.rejects(fresh, { name: "AbortError" });
    const login = request("/auth/login", "POST", {
      email: "test@example.test",
    });
    await aborted;
    pending[2].resolve(Response.json({ csrfToken: "test" }));
    await new Promise((resolve) => setImmediate(resolve));
    pending[3].resolve(Response.json({ id: "new-session" }));
    await login;
    const next = request("/same");
    assert.equal(pending.length, 5);
    pending[4].resolve(Response.json({ items: [2] }));
    assert.deepEqual(await next, { items: [2] });
  } finally {
    globalThis.fetch = original;
  }
});

const baseURL = process.env.SKILLROUTE_E2E_URL;
test(
  "Frontend: UI onboarding, protected drafts, role shell, mobile and errors",
  { skip: !baseURL, timeout: 120000 },
  async () => {
    assert.ok(["localhost", "127.0.0.1"].includes(new URL(baseURL).hostname));
    const browser = await chromium.launch({
      channel: "chrome",
      headless: true,
    });
    const context = await browser.newContext({
      baseURL,
      ignoreHTTPSErrors: true,
      viewport: { width: 1440, height: 1000 },
    });
    const page = await context.newPage();
    page.setDefaultTimeout(10000);
    const errors = [];
    page.on("pageerror", (e) => errors.push(e.message));
    const password = "Example!Password945";
    const email = `ui-${crypto.randomUUID()}@example.test`;
    async function click(name) {
      await page.getByRole("button", { name, exact: true }).click();
    }
    async function link(name) {
      await page.getByRole("link", { name, exact: true }).first().click();
    }
    async function heading(name) {
      await page.getByRole("heading", { name, exact: true }).waitFor();
    }
    async function widthCheck() {
      assert.equal(
        await page.evaluate(
          () => document.documentElement.scrollWidth > innerWidth,
        ),
        false,
        page.url(),
      );
    }
    try {
      await page.goto("/register");
      for (const [label, value] of [
        ["Название организации", "Команда UI"],
        ["Имя", "Анна"],
        ["Фамилия", "Пример"],
        ["Email", email],
        ["Пароль", password],
        ["Повторите пароль", password],
      ])
        await (
          label === "Пароль"
            ? page.locator("input[name=password]")
            : page.getByLabel(label, { exact: true })
        ).fill(value);
      await page
        .locator("form button[type=submit], form button:not([type])")
        .click();
      await heading("Вход в SkillRoute");
      await page.getByLabel("Email", { exact: true }).fill(email);
      await page.getByLabel("Пароль", { exact: true }).fill(password);
      await click("Войти");
      await heading("Здравствуйте, Анна");
      await link("Добавить сотрудника →");
      await page.getByLabel("Имя", { exact: true }).fill("Иван");
      await page.getByLabel("Фамилия", { exact: true }).fill("Тест");
      await page
        .getByLabel("Email сотрудника")
        .fill(`staff-${crypto.randomUUID()}@example.test`);
      await click("Создать учётную запись");
      await heading("Сотрудник добавлен");
      await link("К списку сотрудников");
      await page
        .getByRole("button", { name: "Отключить", exact: true })
        .click();
      await page.getByRole("dialog").waitFor();
      await page.keyboard.press("Escape");
      assert.equal(await page.getByRole("dialog").count(), 0);
      await link("База знаний");
      await page
        .getByLabel("Выбрать файл")
        .setInputFiles(
          new URL("./fixtures/coach-source.docx", import.meta.url).pathname,
        );
      await click("Загрузить");
      await page
        .getByText("Документ загружен, текст извлечён.", { exact: true })
        .waitFor();
      await link("Сценарии");
      await link("Создать сценарий");
      await page
        .getByLabel("Название", { exact: true })
        .fill("Тренировка из интерфейса");
      await page.getByRole("checkbox").first().check();
      page.once("dialog", (d) => d.dismiss());
      await link("База знаний");
      assert.ok(page.url().endsWith("/scenarios/new"));
      for (const [label, value] of [
        ["Описание", "Практические переговоры"],
        ["Цель сотрудника", "Уточнить потребность"],
        ["Роль клиента", "Директор"],
        ["Ситуация", "Выбирает CRM"],
        ["Характер клиента", "Скепсис"],
        ["Потребности клиента", "Автоматизация продаж"],
        ["Начальная реплика", "Здравствуйте"],
      ])
        await page.getByLabel(label, { exact: true }).fill(value);
      await page
        .getByLabel("Типичные возражения", { exact: false })
        .fill("Дорого");
      await click("Сохранить сценарий");
      await page.waitForURL(/\/simulator\/scenarios\/[0-9a-f-]+$/);
      await page
        .getByLabel("Название", { exact: true })
        .fill("Проверенный сценарий");
      const draftUrl = page.url();
      const dismissed = new Promise((resolve) =>
        page.once("dialog", async (d) => {
          await d.dismiss();
          resolve();
        }),
      );
      await page.goBack();
      await dismissed;
      await page.waitForURL(draftUrl);
      await click("Сохранить сценарий");
      await page.getByText("Сценарий сохранён.", { exact: true }).waitFor();
      await click("Активировать сценарий");
      await page
        .getByText("Сценарий активирован и доступен сотрудникам.", {
          exact: true,
        })
        .waitFor();
      await link("← Сценарии");
      for (const width of [1440, 1024, 768, 390]) {
        await page.setViewportSize({ width, height: 1000 });
        await widthCheck();
        if (width < 1100) {
          await click("Открыть меню");
          const drawer = page.getByRole("dialog");
          await drawer
            .getByRole("link", { name: "Результаты", exact: false })
            .waitFor();
          await page.keyboard.press("Escape");
          assert.equal(await drawer.isVisible(), false);
        }
      }
      await page.setViewportSize({ width: 1440, height: 1000 });
      await link("Результаты");
      await page
        .getByText(
          "История тренировок, оценка навыков и сохранённые рекомендации.",
        )
        .waitFor();
      await widthCheck();
      await link("Профиль");
      await heading("Профиль");
      await page.getByText(email, { exact: true }).waitFor();
      await context.route("**/api/reports/overview", (route) =>
        route.fulfill({
          status: 403,
          contentType: "application/problem+json",
          body: "{}",
        }),
      );
      await link("Главная");
      await page
        .getByRole("alert")
        .filter({ hasText: "У вас недостаточно прав для этого действия." })
        .waitFor();
      await context.unroute("**/api/reports/overview");
      await click("Повторить загрузку");
      await page.getByRole("alert").waitFor({ state: "hidden" });
      await context.route("**/api/reports/overview", (route) =>
        route.fulfill({
          status: 401,
          contentType: "application/problem+json",
          body: "{}",
        }),
      );
      await link("Профиль");
      await link("Главная");
      await heading("Вход в SkillRoute");
      await context.unroute("**/api/reports/overview");
      assert.deepEqual(errors, []);
    } finally {
      await browser.close();
    }
  },
);
