import { test } from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { chromium } from "playwright";
const baseURL = process.env.SKILLROUTE_E2E_URL;
const password = "Example!Password945";
test(
  "Sales Simulator: scenario, dialogue, recovery, evaluation and history",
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
    const page = await manager.newPage();
    const learner = await employee.newPage();
    page.setDefaultTimeout(10000);
    learner.setDefaultTimeout(10000);
    const errors = [];
    page.on("pageerror", (e) => errors.push(e.message));
    learner.on("pageerror", (e) => errors.push(e.message));
    async function write(c, path, data, extra = {}) {
      const csrf = await (await c.request.get("/api/auth/csrf-token")).json();
      const r = await c.request.post("/api" + path, {
        data,
        ...extra,
        headers: { "X-CSRF-Token": csrf.csrfToken, ...extra.headers },
      });
      assert.ok(r.ok(), `${path}: ${r.status()} ${await r.text()}`);
      return r;
    }
    async function login(p, email) {
      await p.goto("/login");
      await p.getByLabel("Email", { exact: true }).fill(email);
      await p.getByLabel("Пароль", { exact: true }).fill(password);
      await p.getByRole("button", { name: "Войти", exact: true }).click();
      await p.waitForURL("**/");
    }
    async function visible(p, text) {
      await p.getByText(text, { exact: false }).first().waitFor();
    }
    let failure;
    async function step(name, run) {
      await t.test(name, async () => {
        try {
          await run();
        } catch (e) {
          failure = e;
          throw e;
        }
      });
      if (failure) throw failure;
    }
    const email = `sim-manager-${crypto.randomUUID()}@example.test`;
    const employeeEmail = `sim-employee-${crypto.randomUUID()}@example.test`;
    try {
      await write(manager, "/auth/register", {
        organizationName: "Simulator browser tests",
        firstName: "Руководитель",
        lastName: "Тест",
        email,
        password,
      });
      await login(page, email);
      const created = await (
        await write(manager, "/employees", {
          firstName: "Сотрудник",
          lastName: "Тест",
          email: employeeEmail,
        })
      ).json();
      await write(employee, "/auth/login", {
        email: employeeEmail,
        password: created.temporaryPassword,
      });
      await write(employee, "/auth/change-password", {
        currentPassword: created.temporaryPassword,
        newPassword: password,
      });
      const buffer = await readFile(
        new URL("./fixtures/coach-source.docx", import.meta.url),
      );
      const source = await (
        await write(manager, "/documents", undefined, {
          multipart: {
            file: {
              name: "training.docx",
              mimeType:
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
              buffer,
            },
          },
        })
      ).json();
      let scenarioId;
      let sessionId;
      await step(
        "manager creates independent scenario with selected document",
        async () => {
          await page.goto("/simulator/scenarios");
          await page
            .getByRole("link", { name: "Создать сценарий", exact: true })
            .click();
          await page.getByRole("checkbox").first().check();
          const fields = {
            Название: "Первая встреча с покупателем",
            Описание: "Практическая тренировка CRM",
            "Цель сотрудника":
              "Выяснить потребности и согласовать следующий шаг",
            "Роль клиента": "Директор отдела продаж",
            Ситуация: "Подбирает CRM для команды",
            "Характер клиента": "Сомневается в стоимости",
            "Потребности клиента": "Повысить эффективность продаж",
            "Начальная реплика":
              "Здравствуйте. Мы ищем CRM, но пока сомневаемся.",
          };
          for (const [label, value] of Object.entries(fields))
            await page.getByLabel(label, { exact: true }).fill(value);
          await page
            .getByLabel("Типичные возражения", { exact: false })
            .fill("Слишком дорого\nСложно внедрить");
          await page
            .getByRole("button", { name: "Сохранить сценарий" })
            .click();
          await page.waitForURL(/\/simulator\/scenarios\/[0-9a-f-]+$/);
          scenarioId = page.url().split("/").pop();
        },
      );
      await step("manager activates scenario and sees it in list", async () => {
        await page
          .getByRole("button", { name: "Активировать сценарий" })
          .click();
        await visible(page, "Активен");
        await page.getByRole("link", { name: "← Сценарии" }).click();
        await visible(page, "Первая встреча с покупателем");
      });
      await step(
        "employee sees available scenario without courses or diagnostic",
        async () => {
          await learner.goto("/");
          await learner
            .getByRole("heading", { name: "Тренировки", exact: true })
            .waitFor();
          await visible(learner, "Первая встреча с покупателем");
          await visible(learner, "Осталось тренировок: 3");
          assert.equal(
            await learner.getByText("Слишком дорого", { exact: true }).count(),
            0,
          );
        },
      );
      await step(
        "employee starts session with opening customer message",
        async () => {
          await learner
            .getByRole("button", { name: "Начать тренировку" })
            .click();
          await learner.waitForURL(/\/simulator\/sessions\/[0-9a-f-]+$/);
          sessionId = learner.url().split("/").pop();
          await visible(learner, "Здравствуйте. Мы ищем CRM");
          await visible(learner, "Тестовый ИИ");
        },
      );
      await step(
        "waiting indicator and provider error keep retry available",
        async () => {
          let release;
          const blocked = new Promise((resolve) => (release = resolve));
          await learner.route(
            "**/api/simulator/sessions/*/messages",
            async (route) => {
              await blocked;
              await route.fulfill({
                status: 503,
                contentType: "application/problem+json",
                body: JSON.stringify({ code: "ai_unavailable", status: 503 }),
              });
            },
            { times: 1 },
          );
          await learner
            .getByLabel("Ваше сообщение")
            .fill("Какие сложности сейчас возникают в работе менеджеров?");
          await learner
            .getByRole("button", { name: "Отправить сообщение", exact: true })
            .click();
          await visible(learner, "ИИ обрабатывает запрос");
          release();
          await visible(learner, "ИИ-провайдер временно недоступен");
          await learner
            .getByRole("button", { name: "Повторить отправку" })
            .waitFor();
        },
      );
      await step(
        "safe retry appends exactly one employee and one customer message",
        async () => {
          await learner.route(
            "**/api/simulator/sessions/*/messages",
            (route) =>
              route.fulfill({
                status: 422,
                contentType: "application/problem+json",
                body: JSON.stringify({
                  code: "simulation_context_limit",
                  status: 422,
                }),
              }),
            { times: 1 },
          );
          await learner
            .getByRole("button", { name: "Повторить отправку" })
            .click();
          await learner
            .getByRole("button", { name: "Изменить неотправленное сообщение" })
            .click();
          await learner
            .getByRole("button", { name: "Отправить сообщение", exact: true })
            .click();
          await visible(learner, "Спасибо за уточнение");
          assert.equal(await learner.locator(".simulation-bubble").count(), 3);
        },
      );
      await step("dialogue is restored after page reload", async () => {
        await learner.reload();
        await visible(learner, "Какие сложности сейчас возникают");
        assert.equal(await learner.locator(".simulation-bubble").count(), 3);
      });
      await step(
        "employee continues dialogue then confirms completion",
        async () => {
          await learner
            .getByLabel("Ваше сообщение")
            .fill(
              "Давайте согласуем встречу и обсудим бюджет и сроки внедрения.",
            );
          await learner
            .getByRole("button", { name: "Отправить сообщение", exact: true })
            .click();
          await learner.locator(".simulation-bubble").nth(4).waitFor();
          await learner
            .getByRole("button", { name: "Завершить переговоры", exact: true })
            .click();
          await learner
            .getByRole("button", { name: "Подтвердить завершение" })
            .click();
        },
      );
      await step(
        "evaluation shows five criteria and recommendations",
        async () => {
          await learner
            .getByRole("heading", { name: "Оценка переговоров: 60%" })
            .waitFor();
          for (const name of [
            "Выявление потребностей",
            "Презентация продукта",
            "Работа с возражениями",
            "Корректность аргументации",
            "Завершение переговоров",
          ])
            await learner
              .getByRole("heading", { name: new RegExp(name + ": 3/5") })
              .waitFor();
          await learner
            .getByRole("heading", { name: "Рекомендации", exact: true })
            .waitFor();
          await visible(learner, "ориентировочная учебная обратная связь");
          assert.equal(await learner.getByLabel("Ваше сообщение").count(), 0);
        },
      );
      await step(
        "history and remaining attempts are available directly",
        async () => {
          await learner
            .getByRole("link", { name: "К тренировкам", exact: true })
            .click();
          await visible(learner, "Результат: 60%");
          await visible(learner, "Осталось тренировок: 2");
        },
      );
      await step("manager views employee result and transcript", async () => {
        await page.goto("/simulator/results");
        await page
          .getByRole("heading", { name: "Результаты переговоров", exact: true })
          .waitFor();
        await page
          .getByRole("link", { name: "Открыть оценку и переписку" })
          .click();
        await visible(page, "Оценка переговоров: 60%");
        await visible(page, "Какие сложности сейчас возникают");
        assert.equal(await page.getByLabel("Ваше сообщение").count(), 0);
      });
      await step(
        "fresh employee login restores result and full transcript",
        async () => {
          await learner
            .getByRole("button", { name: "Выйти", exact: true })
            .click();
          await learner.waitForURL("**/login");
          await login(learner, employeeEmail);
          await learner.goto(`/simulator/sessions/${sessionId}`);
          await visible(learner, "Оценка переговоров: 60%");
          assert.equal(await learner.locator(".simulation-bubble").count(), 5);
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
