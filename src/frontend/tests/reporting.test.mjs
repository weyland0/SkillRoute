import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { chromium } from 'playwright';
const baseURL = process.env.SKILLROUTE_E2E_URL;
const password = 'Example!Password945';
test(
  'Reporting: real counters, theory, practice, filters, owners and fresh login',
  { skip: !baseURL, timeout: 120000 },
  async (t) => {
    assert.ok(['localhost', '127.0.0.1'].includes(new URL(baseURL).hostname));
    const browser = await chromium.launch({
      channel: process.env.SKILLROUTE_E2E_BROWSER || 'chrome',
      headless: true,
    });
    const manager = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const employee = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const foreign = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    const page = await manager.newPage();
    const learner = await employee.newPage();
    page.setDefaultTimeout(10000);
    learner.setDefaultTimeout(10000);
    const errors = [];
    page.on('pageerror', (e) => errors.push(e.message));
    learner.on('pageerror', (e) => errors.push(e.message));
    async function write(c, path, data, extra = {}) {
      const csrf = await (await c.request.get('/api/auth/csrf-token')).json();
      const r = await c.request.post('/api' + path, {
        data,
        ...extra,
        headers: { 'X-CSRF-Token': csrf.csrfToken, ...extra.headers },
      });
      assert.ok(r.ok(), `${path}: ${r.status()} ${await r.text()}`);
      return r;
    }
    async function login(p, email) {
      await p.goto('/login');
      await p.getByLabel('Email', { exact: true }).fill(email);
      await p.getByLabel('Пароль', { exact: true }).fill(password);
      await p.getByRole('button', { name: 'Войти', exact: true }).click();
      await p.waitForURL('**/');
    }
    async function see(p, text) {
      await p.getByText(text, { exact: false }).first().waitFor();
    }
    async function card(p, label, value) {
      const c = p.getByRole('heading', { name: label, exact: true }).locator('..');
      await c.getByText(String(value), { exact: true }).waitFor();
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
    const email = `report-manager-${crypto.randomUUID()}@example.test`;
    const employeeEmail = `report-employee-${crypto.randomUUID()}@example.test`;
    try {
      await write(manager, '/auth/register', {
        organizationName: 'Reporting browser tests',
        firstName: 'Руководитель',
        lastName: 'Тест',
        email,
        password,
      });
      await login(page, email);
      await step('empty organization shows no invented progress', async () => {
        await page.getByRole('link', { name: 'Аналитика', exact: true }).click();
        await page.getByRole('heading', { name: 'Аналитика организации' }).waitFor();
        await card(page, 'Сотрудников', 0);
        await card(page, 'Средний прогресс', 'Нет данных');
        await see(page, 'Назначений пока нет.');
      });
      const created = await (
        await write(manager, '/employees', { firstName: 'Анна', lastName: 'Факт', email: employeeEmail })
      ).json();
      const second = await (
        await write(manager, '/employees', {
          firstName: 'Иван',
          lastName: 'Пустой',
          email: `empty-${crypto.randomUUID()}@example.test`,
        })
      ).json();
      await write(employee, '/auth/login', { email: employeeEmail, password: created.temporaryPassword });
      await write(employee, '/auth/change-password', {
        currentPassword: created.temporaryPassword,
        newPassword: password,
      });
      const buffer = await readFile(new URL('./fixtures/coach-source.docx', import.meta.url));
      const source = await (
        await write(manager, '/documents', undefined, {
          multipart: {
            file: {
              name: 'report-source.docx',
              mimeType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
              buffer,
            },
          },
        })
      ).json();
      const generated = await write(manager, '/programs/generate', {
        title: 'Отчётность учебной программы',
        sourceDocumentIds: [source.id],
      });
      const program = await generated.json();
      await write(
        manager,
        `/programs/${program.id}/publish`,
        { reviewConfirmed: true },
        { headers: { 'If-Match': generated.headers().etag } },
      );
      const assigned = await (
        await write(manager, '/learning-assignments', {
          learningProgramId: program.id,
          employeeIds: [created.employee.id, second.employee.id],
        })
      ).json();
      const assignment = assigned.find((a) => a.employeeId === created.employee.id).id;
      const otherAssignment = assigned.find((a) => a.employeeId === second.employee.id).id;
      await write(employee, `/my-learning/${assignment}/diagnostic/submit`, {
        attemptId: crypto.randomUUID(),
        answers: program.lessons.map((l) => ({ questionId: l.questions[0].id, selectedOptionIndex: 0 })),
      });
      const lesson = program.lessons[0];
      for (const option of [1, 0])
        await write(employee, `/my-learning/${assignment}/lessons/${lesson.id}/attempts`, {
          attemptId: crypto.randomUUID(),
          answers: lesson.questions.map((q) => ({ questionId: q.id, selectedOptionIndex: option })),
        });
      const scenario = await (
        await write(manager, '/simulator/scenarios', {
          programId: program.id,
          title: 'Практика аналитики',
          description: 'Учебные переговоры',
          employeeGoal: 'Выяснить потребности',
          customerRole: 'Покупатель',
          situation: 'Выбирает CRM',
          customerBehavior: 'Сомневается',
          objections: ['Дорого'],
          openingMessage: 'Здравствуйте.',
        })
      ).json();
      await write(manager, `/simulator/scenarios/${scenario.id}/activate`, { version: scenario.version });
      const session = await (
        await write(employee, '/simulator/sessions', {
          assignmentId: assignment,
          scenarioId: scenario.id,
          requestId: crypto.randomUUID(),
        })
      ).json();
      await write(employee, `/simulator/sessions/${session.id}/messages`, {
        clientMessageId: crypto.randomUUID(),
        text: 'Какие задачи вам важно решить?',
      });
      await write(employee, `/simulator/sessions/${session.id}/complete`);
      await step('dashboard uses real organization facts and distribution', async () => {
        await page.reload();
        await card(page, 'Сотрудников', 2);
        await card(page, 'Опубликованных программ', 1);
        await card(page, 'Назначений', 2);
        await card(page, 'Завершено', 1);
        await card(page, 'Средний прогресс', '50%');
        await page.getByRole('img', { name: 'Не начато: 1, в процессе: 0, завершено: 1' }).waitFor();
      });
      await step('program report shows diagnostic sample and best lesson scores', async () => {
        await page.getByRole('link', { name: program.title, exact: true }).click();
        await page.getByRole('heading', { name: program.title, exact: true }).waitFor();
        await card(page, 'Доля завершения', '50%');
        await card(page, 'Диагностика', '100%');
        await card(page, 'Средний лучший балл тестов', '100%');
        await see(page, 'Диагностик: 1');
      });
      await step('employee report retains program and owner context', async () => {
        await page.getByRole('link', { name: 'Анна Факт', exact: true }).click();
        await page.getByRole('heading', { name: 'Отчёт сотрудника', exact: true }).waitFor();
        await see(page, employeeEmail);
        await card(page, 'Средний прогресс', '100%');
        await page.getByRole('link', { name: program.title, exact: true }).click();
      });
      await step('assignment report shows diagnostic themes, lesson dates and every attempt', async () => {
        await page.getByRole('heading', { name: 'Входная диагностика', exact: true }).waitFor();
        await see(page, 'Результат диагностики: 100%');
        const table = page
          .getByRole('heading', { name: 'История попыток тестов', exact: true })
          .locator('..')
          .getByRole('table');
        assert.equal(await table.getByRole('row').count(), 3);
        await table.getByText('0%', { exact: true }).waitFor();
        await table.getByText('100%', { exact: true }).waitFor();
        await page.getByRole('heading', { name: 'Прогресс по урокам', exact: true }).waitFor();
      });
      await step('practice report shows five criteria, saved advice and one real chart point', async () => {
        await page.getByRole('tab', { name: 'История переговоров', exact: true }).click();
        await card(page, 'Средняя оценка переговоров', '60%');
        await page.getByRole('heading', { name: 'Пять критериев переговоров', exact: true }).waitFor();
        assert.equal(await page.locator('.report-criteria article').count(), 5);
        await see(page, 'Уточните бюджет, сроки');
        await see(page, 'Одна оценка не позволяет делать вывод');
        await page.getByRole('img', { name: 'Динамика оценок переговоров по датам' }).waitFor();
        assert.equal(await page.locator('.report-chart circle').count(), 1);
      });
      await step('load error and retry do not invent metric values', async () => {
        const rejected = (route) =>
          route.fulfill({
            status: 503,
            contentType: 'application/problem+json',
            body: JSON.stringify({ code: 'internal_error', status: 503 }),
          });
        await page.route('**/api/reports/overview*', rejected);
        await page.goto('/reports');
        await page.getByRole('button', { name: 'Повторить загрузку', exact: true }).waitFor();
        await page.unroute('**/api/reports/overview*', rejected);
        await page.getByRole('button', { name: 'Повторить загрузку', exact: true }).click();
        await card(page, 'Назначений', 2);
      });
      await step('assignment status filter is reflected in aggregates', async () => {
        await page.getByLabel('Статус назначения', { exact: true }).selectOption('notStarted');
        await page.getByRole('button', { name: 'Применить фильтры', exact: true }).click();
        await card(page, 'Назначений', 1);
        await card(page, 'Средний прогресс', '0%');
      });
      await step('employee list paginates without mixing rows', async () => {
        await page.goto('/reports/employees?limit=1');
        await page.getByRole('heading', { name: 'Отчёты по сотрудникам', exact: true }).waitFor();
        await page.getByRole('button', { name: 'Следующая страница', exact: true }).click();
        await page.waitForURL(/offset=1/);
        await page.getByRole('button', { name: 'Первая страница', exact: true }).waitFor();
        assert.equal(await page.getByRole('table').getByRole('row').count(), 2);
      });
      await step('employee own results exclude peers and organization analytics', async () => {
        await learner.goto('/');
        await learner.getByRole('link', { name: 'Мои результаты', exact: true }).click();
        await card(learner, 'Назначений', 1);
        assert.equal(await learner.getByText('Иван Пустой', { exact: false }).count(), 0);
        await learner.getByRole('link', { name: program.title, exact: true }).click();
        await see(learner, 'Результат диагностики: 100%');
        assert.equal(
          (await employee.request.get(`/api/my-reports/assignments/${otherAssignment}`)).status(),
          404,
        );
        await learner.goto('/reports');
        await learner.getByRole('heading', { name: 'Мои программы', exact: true }).waitFor();
      });
      await step('foreign organization cannot read program, employee or assignment reports', async () => {
        const email2 = `foreign-${crypto.randomUUID()}@example.test`;
        await write(foreign, '/auth/register', {
          organizationName: 'Foreign organization',
          firstName: 'Другой',
          lastName: 'Руководитель',
          email: email2,
          password,
        });
        await write(foreign, '/auth/login', { email: email2, password });
        for (const path of [
          `programs/${program.id}`,
          `employees/${created.employee.id}`,
          `assignments/${assignment}`,
        ])
          assert.equal((await foreign.request.get('/api/reports/' + path)).status(), 404);
      });
      await step('fresh employee login restores saved analytics and recommendations', async () => {
        await learner.getByRole('button', { name: 'Выйти', exact: true }).click();
        await learner.waitForURL('**/login');
        await login(learner, employeeEmail);
        await learner.getByRole('link', { name: 'Мои результаты', exact: true }).click();
        await learner.getByRole('tab', { name: 'Практика переговоров', exact: true }).click();
        await card(learner, 'Успешно оценено', 1);
        await card(learner, 'Средняя оценка переговоров', '60%');
        await see(learner, 'Уточните бюджет, сроки');
        await learner.getByLabel('Оценивание', { exact: true }).selectOption('failed');
      await learner.getByRole('button', { name: 'Применить фильтры практики', exact: true }).click();
      await card(learner, 'Успешно оценено', 0);
      await card(learner, 'Средняя оценка переговоров', 'Нет данных');
      await learner.getByLabel('Оценивание', { exact: true }).selectOption('completed');
      await learner.getByLabel('Сценарий', { exact: true }).selectOption(scenario.id);
      await learner.getByRole('button', { name: 'Применить фильтры практики', exact: true }).click();
      await card(learner, 'Средняя оценка переговоров', '60%');
      assert.deepEqual(errors, []);
      });
    } finally {
      await manager.close();
      await employee.close();
      await foreign.close();
      await browser.close();
    }
  },
);
