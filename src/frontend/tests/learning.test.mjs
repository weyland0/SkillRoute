import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { chromium } from 'playwright';

// Run against a local instance configured with FakeLlmClient and an isolated test database.
const baseURL = process.env.SKILLROUTE_E2E_URL;
const password = 'Example!Password945';
test(
  'Learning Coach: manager assignment, employee learning and persisted results',
  { skip: !baseURL, timeout: 120000 },
  async (t) => {
    const url = new URL(baseURL);
    assert.ok(['localhost', '127.0.0.1'].includes(url.hostname), 'E2E may only use a local test instance');
    const browser = await chromium.launch({
      channel: process.env.SKILLROUTE_E2E_BROWSER || 'chrome',
      headless: true,
    });
    const manager = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const employee = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const page = await manager.newPage();
    const learner = await employee.newPage();
    page.setDefaultTimeout(8000);
    learner.setDefaultTimeout(8000);
    const errors = [];
    page.on('pageerror', (e) => errors.push(e.message));
    learner.on('pageerror', (e) => errors.push(e.message));
    async function write(context, path, data, extra = {}) {
      const csrf = await (await context.request.get('/api/auth/csrf-token')).json();
      const r = await context.request.post('/api' + path, {
        data,
        ...extra,
        headers: { 'X-CSRF-Token': csrf.csrfToken, ...extra.headers },
      });
      assert.ok(r.ok(), `${path}: ${r.status()} ${await r.text()}`);
      return r;
    }
    async function login(p, email, pass = password) {
      await p.goto('/login');
      await p.getByLabel('Email', { exact: true }).fill(email);
      await p.getByLabel('Пароль', { exact: true }).fill(pass);
      await p.getByRole('button', { name: 'Войти', exact: true }).click();
      await p.waitForURL('**/');
    }
    async function text(p, value) {
      await p.getByText(value, { exact: false }).first().waitFor();
    }
    const email = `manager-${crypto.randomUUID()}@example.test`;
    const employeeEmail = `employee-${crypto.randomUUID()}@example.test`;
    let stepFailure;
    async function step(name, run) {
      await t.test(name, async () => {
        try {
          await run();
        } catch (error) {
          stepFailure = error;
          throw error;
        }
      });
      if (stepFailure) throw stepFailure;
    }
    try {
      await write(manager, '/auth/register', {
        organizationName: 'Coach browser tests',
        firstName: 'Руководитель',
        lastName: 'Тест',
        email,
        password,
      });
      await login(page, email);
      const created = await (
        await write(manager, '/employees', { firstName: 'Сотрудник', lastName: 'Тест', email: employeeEmail })
      ).json();
      await write(employee, '/auth/login', { email: employeeEmail, password: created.temporaryPassword });
      await write(employee, '/auth/change-password', {
        currentPassword: created.temporaryPassword,
        newPassword: password,
      });
      await step('employee empty state', async () => {
        await learner.goto('/');
        await text(learner, 'Вам пока не назначены программы');
      });
      const buffer = await readFile(new URL('./fixtures/coach-source.docx', import.meta.url));
      const ids = [];
      for (let i = 0; i < 2; i++) {
        const r = await write(manager, '/documents', undefined, {
          multipart: {
            file: {
              name: `source${i}.docx`,
              mimeType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
              buffer,
            },
          },
        });
        ids.push((await r.json()).id);
      }
      const generated = await write(manager, '/programs/generate', {
        title: 'Проверка обучения в браузере',
        sourceDocumentIds: ids,
      });
      const program = await generated.json();
      await write(
        manager,
        `/programs/${program.id}/publish`,
        { reviewConfirmed: true },
        { headers: { 'If-Match': generated.headers().etag } },
      );
      await step('manager assigns a published program in UI', async () => {
        await page.goto(`/programs/${program.id}`);
        await page.getByRole('link', { name: 'Назначить сотрудникам' }).click();
        await page.getByRole('checkbox').check();
        await page.getByRole('button', { name: 'Подтвердить назначение' }).click();
        await text(page, 'Программа назначена выбранным сотрудникам');
      });
      let assignmentId;
      await step('assigned program and progress', async () => {
        await learner.reload();
        await learner.getByRole('link', { name: 'Начать', exact: true }).click();
        await text(learner, 'Пройдено 0 из 2 уроков');
        assignmentId = learner.url().split('/').pop();
      });
      await step('diagnostic questions and submission', async () => {
        await learner.getByRole('link', { name: 'Начать диагностику' }).click();
        await learner.locator('fieldset').first().waitFor();
        for (const field of await learner.locator('fieldset').all())
          await field.getByRole('radio').nth(1).check();
        await learner.getByRole('button', { name: 'Отправить ответы' }).click();
        await learner.waitForURL(`**/learning/${assignmentId}`);
      });
      await step('diagnostic results and recommendations do not complete lessons', async () => {
        await text(learner, 'Результат: 0%');
        await text(learner, 'Рекомендованный порядок изучения');
        await text(learner, 'Пройдено 0 из 2 уроков');
        assert.equal(
          await learner.getByText('Рекомендуем изучить в первую очередь.', { exact: true }).count(),
          2,
        );
      });
      await step('open recommended lesson safely', async () => {
        await learner.getByRole('link', { name: /^Следующий урок:/ }).click();
        await text(learner, 'Сначала менеджер выясняет задачу клиента');
        await text(learner, 'Осталось попыток: 3');
      });
      await step('failed quiz and detailed result', async () => {
        await learner.getByRole('link', { name: 'Пройти тест' }).click();
        await learner.getByRole('radio').nth(1).check();
        await learner.getByRole('button', { name: 'Отправить ответы' }).click();
        await learner.getByRole('heading', { name: 'Попытка 1: 0% — Не пройден' }).waitFor();
        await text(learner, 'Правильный ответ:');
      });
      await step('retry succeeds and retains previous attempt', async () => {
        await learner.getByRole('link', { name: 'Пройти тест' }).click();
        await learner.getByRole('radio').first().check();
        await learner.getByRole('button', { name: 'Отправить ответы' }).click();
        await learner.getByRole('heading', { name: 'Попытка 2: 100% — Пройден' }).waitFor();
        await learner.getByRole('heading', { name: 'Попытка 1: 0% — Не пройден' }).waitFor();
      });
      await step('course remains in progress until every lesson is passed', async () => {
        await learner.getByRole('link', { name: '← К программе' }).click();
        await text(learner, 'Пройдено 1 из 2 уроков');
        assert.equal(await learner.getByText(/Обучение завершено/).count(), 0);
      });
      await step('passing final lesson completes course', async () => {
        await learner.getByRole('link', { name: /^Следующий урок:/ }).click();
        await learner.getByRole('link', { name: 'Пройти тест' }).click();
        await learner.getByRole('radio').first().check();
        await learner.getByRole('button', { name: 'Отправить ответы' }).click();
        await learner.getByRole('heading', { name: 'Попытка 1: 100% — Пройден' }).waitFor();
        await learner.getByRole('link', { name: '← К программе' }).click();
        await text(learner, 'Обучение завершено');
        await text(learner, 'Пройдено 2 из 2 уроков');
      });
      await step('manager sees completed program and diagnostic score', async () => {
        await page.goto(`/assignments/${assignmentId}`);
        await text(page, 'Обучение завершено');
        await text(page, 'Результат: 0%');
        await text(page, 'Пройдено 2 из 2 уроков');
      });
      await step('progress survives logout and a fresh login', async () => {
        await learner.getByRole('button', { name: 'Выйти', exact: true }).click();
        await learner.waitForURL('**/login');
        await login(learner, employeeEmail);
        await learner.getByRole('link', { name: 'Результаты', exact: true }).click();
        await text(learner, 'Обучение завершено');
        assert.deepEqual(errors, []);
      });
    } finally {
      await manager.close();
      await employee.close();
      await browser.close();
    }
  },
);
