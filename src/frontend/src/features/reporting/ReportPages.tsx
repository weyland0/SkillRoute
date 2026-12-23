import { useEffect, useState, type ReactNode, type FormEvent } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { api, problemMessage, type Employee as Staff } from '../../shared/api';
import { programsApi } from '../designer/programsApi';
import { useSession } from '../../app/Session';
import {
  reportsApi,
  type Metrics,
  type AssignmentRow,
  type SalesReport,
  type SalesSession,
  type ProgramRow,
  type EmployeeRow,
} from './reportsApi';
export const metric = (n: number | null | undefined, unit = '%') =>
  n == null ? 'Нет данных' : new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 2 }).format(n) + unit;
const date = (d: string | null) => (d ? new Date(d).toLocaleString('ru-RU') : '—');
const statuses: Record<string, string> = {
  notStarted: 'Не начато',
  inProgress: 'В процессе',
  completed: 'Завершено',
  passed: 'Пройден',
  active: 'Идёт тренировка',
  abandoned: 'Прервано',
  failed: 'Не удалось оценить',
};
function useReport<T>(key: string, fetcher: () => Promise<T>) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);
  useEffect(() => {
    let active = true;
    setData(null);
    setError('');
    fetcher()
      .then((x) => {
        if (active) setData(x);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [key, reload]);
  return { data, error, retry: () => setReload((x) => x + 1) };
}
function Loading({ error, retry }: { error: string; retry: () => void }) {
  return error ? (
    <div className="notice error" role="alert">
      {error}{' '}
      <button className="button button-outline" onClick={retry}>
        Повторить загрузку
      </button>
    </div>
  ) : (
    <p role="status">Загрузка отчёта…</p>
  );
}
function Cards({ values }: { values: [string, ReactNode][] }) {
  return (
    <div className="report-cards">
      {values.map(([label, value]) => (
        <section className="panel report-card" key={label}>
          <h3>{label}</h3>
          <strong>{value}</strong>
        </section>
      ))}
    </div>
  );
}
function LearningCards({ m }: { m: Metrics }) {
  return (
    <>
      <Cards
        values={[
          ['Назначений', m.assignmentCount],
          ['Начали обучение', m.startedCount],
          ['В процессе', m.inProgressCount],
          ['Завершено', m.completedCount],
          ['Средний прогресс', metric(m.averageProgress)],
          ['Доля завершения', metric(m.completionRate)],
          ['Диагностика', metric(m.averageDiagnosticScore)],
          ['Средний лучший балл тестов', metric(m.averageBestTestScore)],
        ]}
      />
      <p className="hint">
        Средний прогресс — доля завершённых уроков по назначениям, включая неначатые курсы. Это не
        профессиональная готовность. Диагностик: {m.diagnosticCount}; пар «сотрудник–урок» с тестами:{' '}
        {m.testedLessonCount}. Пересдачи учитываются лучшим результатом.
      </p>
    </>
  );
}
function Distribution({ m }: { m: Metrics }) {
  return (
    <section className="panel">
      <h2>Назначения по статусам</h2>
      {m.assignmentCount === 0 ? (
        <p>Назначений пока нет.</p>
      ) : (
        <div
          className="report-distribution"
          role="img"
          aria-label={`Не начато: ${m.notStartedCount}, в процессе: ${m.inProgressCount}, завершено: ${m.completedCount}`}
        >
          {(
            [
              ['Не начато', m.notStartedCount],
              ['В процессе', m.inProgressCount],
              ['Завершено', m.completedCount],
            ] as [string, number][]
          ).map(([label, n], i) => (
            <div key={label}>
              <span>
                {label}: {n}
              </span>
              <div className="report-bar">
                <span
                  className={'report-bar-fill shade-' + i}
                  style={{ width: `${(100 * n) / m.assignmentCount}%` }}
                />
              </div>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
function NextPage({ next }: { next: number | null }) {
  const [params, setParams] = useSearchParams();
  if (next === null && !params.has('offset')) return null;
  return (
    <div className="actions">
      {params.has('offset') && (
        <button
          className="button button-outline"
          onClick={() => {
            const p = new URLSearchParams(params);
            p.delete('offset');
            setParams(p);
          }}
        >
          Первая страница
        </button>
      )}
      {next !== null && (
        <button
          className="button button-outline"
          onClick={() => {
            const p = new URLSearchParams(params);
            p.set('offset', String(next));
            setParams(p);
          }}
        >
          Следующая страница
        </button>
      )}
    </div>
  );
}
function LearningFilters({
  program = true,
  employee = true,
  status = true,
}: {
  program?: boolean;
  employee?: boolean;
  status?: boolean;
}) {
  const { user } = useSession();
  const manager = user?.role === 'manager';
  const [params, setParams] = useSearchParams();
  const [programs, setPrograms] = useState<{ id: string; title: string }[]>([]);
  const [staff, setStaff] = useState<Staff[]>([]);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    const controller = new AbortController();
    (async () => {
      if (program) {
        const all: { id: string; title: string }[] = [];
        if (manager) {
          let cursor: string | null = null;
          do {
            const p = await programsApi.list('published', cursor, controller.signal);
            all.push(...p.items);
            cursor = p.nextCursor;
          } while (cursor && active);
        } else {
          let offset: number | null = 0;
          while (offset !== null && active) {
            const p = await reportsApi.mine('limit=100&offset=' + offset);
            all.push(
              ...p.assignments.items.map((x) => ({ id: x.assignment.programId, title: x.programTitle })),
            );
            offset = p.assignments.nextOffset;
          }
        }
        if (active) setPrograms(all);
      }
      if (manager && employee) {
        const all: Staff[] = [];
        let offset: number | null = 0;
        while (offset !== null && active) {
          const p = await api.employees(offset);
          all.push(...p.items);
          offset = p.nextOffset;
        }
        if (active) setStaff(all);
      }
    })().catch((e) => {
      if (active) setError(problemMessage(e));
    });
    return () => {
      active = false;
      controller.abort();
    };
  }, [manager, program, employee]);
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const f = new FormData(e.currentTarget);
    const q = new URLSearchParams();
    for (const k of ['programId', 'employeeId', 'status']) if (f.get(k)) q.set(k, String(f.get(k)));
    setParams(q);
  }
  return (
    <form className="panel report-filters" onSubmit={submit}>
      {error && <p role="alert">{error}</p>}
      {program && (
        <label>
          Программа
          <select name="programId" aria-label="Программа" defaultValue={params.get('programId') ?? ''}>
            <option value="">Все программы</option>
            {programs.map((p) => (
              <option key={p.id} value={p.id}>
                {p.title}
              </option>
            ))}
          </select>
        </label>
      )}
      {manager && employee && (
        <label>
          Сотрудник
          <select name="employeeId" aria-label="Сотрудник" defaultValue={params.get('employeeId') ?? ''}>
            <option value="">Все сотрудники</option>
            {staff.map((e) => (
              <option key={e.id} value={e.id}>
                {e.firstName} {e.lastName}
                {!e.isActive ? ' (отключён)' : ''}
              </option>
            ))}
          </select>
        </label>
      )}
      {status && (
        <label>
          Статус назначения
          <select name="status" aria-label="Статус назначения" defaultValue={params.get('status') ?? ''}>
            <option value="">Все статусы</option>
            <option value="notStarted">Не начато</option>
            <option value="inProgress">В процессе</option>
            <option value="completed">Завершено</option>
          </select>
        </label>
      )}
      <button className="button button-outline">Применить фильтры</button>
    </form>
  );
}
function ProgramTable({ rows }: { rows: ProgramRow[] }) {
  return rows.length === 0 ? (
    <p className="panel empty">Опубликованных программ пока нет.</p>
  ) : (
    <div className="panel table-scroll">
      <table>
        <thead>
          <tr>
            <th>Программа</th>
            <th>Назначений</th>
            <th>Завершено</th>
            <th>Средний прогресс</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.program.id}>
              <td>
                <Link to={'/reports/programs/' + r.program.id}>{r.program.title}</Link>
              </td>
              <td>{r.metrics.assignmentCount}</td>
              <td>{r.metrics.completedCount}</td>
              <td>{metric(r.metrics.averageProgress)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
function EmployeeTable({ rows }: { rows: EmployeeRow[] }) {
  return rows.length === 0 ? (
    <p className="panel empty">Сотрудников пока нет.</p>
  ) : (
    <div className="panel table-scroll">
      <table>
        <thead>
          <tr>
            <th>Сотрудник</th>
            <th>Назначений</th>
            <th>Завершено</th>
            <th>Средний прогресс</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.employee.id}>
              <td>
                <Link to={'/reports/employees/' + r.employee.id}>
                  {r.employee.firstName} {r.employee.lastName}
                </Link>
                {!r.employee.isActive && <span> · Отключён</span>}
              </td>
              <td>{r.metrics.assignmentCount}</td>
              <td>{r.metrics.completedCount}</td>
              <td>{metric(r.metrics.averageProgress)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
function AssignmentTable({ rows, own }: { rows: AssignmentRow[]; own: boolean }) {
  return rows.length === 0 ? (
    <p className="panel empty">Назначений по выбранным фильтрам нет.</p>
  ) : (
    <div className="panel table-scroll">
      <table>
        <thead>
          <tr>
            <th>Программа / сотрудник</th>
            <th>Назначена</th>
            <th>Статус</th>
            <th>Прогресс</th>
            <th>Диагностика</th>
            <th>Средний лучший балл тестов</th>
            <th>Завершена</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.assignment.id}>
              <td>
                <Link to={(own ? '/my-results' : '/reports') + '/assignments/' + r.assignment.id}>
                  {r.programTitle}
                </Link>
                {!own && (
                  <p>
                    <Link to={'/reports/employees/' + r.assignment.employeeId}>{r.employeeName}</Link>
                  </p>
                )}
              </td>
              <td>{date(r.assignment.assignedAtUtc)}</td>
              <td>{statuses[r.assignment.status]}</td>
              <td>
                {metric(r.assignment.progressPercent)} · {r.assignment.passedLessonsCount}/
                {r.assignment.lessonCount}
              </td>
              <td>{metric(r.assignment.diagnosticScorePercent)}</td>
              <td>{metric(r.assignment.averageBestTestScore)}</td>
              <td>{date(r.assignment.completedAtUtc)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
export function AnalyticsHome() {
  const [params] = useSearchParams();
  const q = params.toString();
  const r = useReport(q, () =>
    Promise.all([
      reportsApi.overview(q),
      reportsApi.programs(q + '&limit=5'),
      reportsApi.employees(q + '&limit=5'),
    ]),
  );
  return (
    <>
      <div className="page-intro">
        <h1>Аналитика организации</h1>
        <p>Фактические результаты обучения и практики.</p>
        <nav className="actions">
          <Link to="/reports/programs">Все программы</Link>
          <Link to="/reports/employees">Все сотрудники</Link>
          <Link to="/reports/sales-performance">Аналитика переговоров</Link>
        </nav>
      </div>
      <LearningFilters />
      {!r.data ? (
        <Loading error={r.error} retry={r.retry} />
      ) : (
        <>
          <Cards
            values={[
              ['Сотрудников', r.data[0].employeeCount],
              ['Опубликованных программ', r.data[0].publishedProgramCount],
            ]}
          />
          <LearningCards m={r.data[0].learning} />
          <Distribution m={r.data[0].learning} />
          <h2>Учебные программы</h2>
          <ProgramTable rows={r.data[1].items} />
          <h2>Сотрудники</h2>
          <EmployeeTable rows={r.data[2].items} />
        </>
      )}
    </>
  );
}
export function ReportIndex({ kind }: { kind: 'programs' | 'employees' }) {
  const [params] = useSearchParams();
  const q = params.toString();
  const r = useReport(kind + q, async () =>
    kind === 'programs'
      ? { programs: await reportsApi.programs(q), employees: null }
      : { programs: null, employees: await reportsApi.employees(q) },
  );
  return (
    <>
      <Link to="/reports">← Аналитика</Link>
      <h1>{kind === 'programs' ? 'Отчёты по программам' : 'Отчёты по сотрудникам'}</h1>
      <LearningFilters />
      {!r.data ? (
        <Loading error={r.error} retry={r.retry} />
      ) : (
        <>
          {r.data.programs ? (
            <ProgramTable rows={r.data.programs.items} />
          ) : (
            <EmployeeTable rows={r.data.employees!.items} />
          )}
          <NextPage next={(r.data.programs ?? r.data.employees)!.nextOffset} />
        </>
      )}
    </>
  );
}
export function ProgramReportPage() {
  const { id = '' } = useParams();
  const [params] = useSearchParams();
  const q = params.toString();
  const r = useReport(id + q, () => reportsApi.program(id, q));
  return (
    <>
      <Link to="/reports/programs">← Программы</Link>
      <LearningFilters program={false} />
      {!r.data ? (
        <Loading error={r.error} retry={r.retry} />
      ) : (
        <>
          <h1>{r.data.program.title}</h1>
          <p>
            {r.data.program.description} · Уроков: {r.data.program.lessons.length}
          </p>
          {r.data.metrics.assignmentCount === 0 && (
            <p className="notice">Программа ещё не назначалась в выбранной выборке.</p>
          )}
          <LearningCards m={r.data.metrics} />
          <section className="panel table-scroll">
            <h2>Тесты уроков</h2>
            <table>
              <thead>
                <tr>
                  <th>Урок</th>
                  <th>Сотрудников с попытками</th>
                  <th>Успешно прошли</th>
                  <th>Средний лучший результат</th>
                  <th>Исчерпали попытки</th>
                </tr>
              </thead>
              <tbody>
                {r.data.lessons.map((l) => (
                  <tr key={l.lessonId}>
                    <td>{l.title}</td>
                    <td>{l.attemptedCount}</td>
                    <td>{l.passedCount}</td>
                    <td>{metric(l.averageBestScore)}</td>
                    <td>{l.exhaustedCount}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
          <h2>Назначения сотрудникам</h2>
          <AssignmentTable rows={r.data.assignments.items} own={false} />
          <NextPage next={r.data.assignments.nextOffset} />
        </>
      )}
    </>
  );
}
export function EmployeeReportPage({ own = false }: { own?: boolean }) {
  const { id = '' } = useParams();
  const [params] = useSearchParams();
  const q = params.toString();
  const r = useReport(`${own}:${id}:${q}`, () => (own ? reportsApi.mine(q) : reportsApi.employee(id, q)));
  const [tab, setTab] = useState<'learning' | 'practice'>('learning');
  return (
    <>
      {!own && <Link to="/reports/employees">← Сотрудники</Link>}
      <h1>{own ? 'Мои результаты' : 'Отчёт сотрудника'}</h1>
      {r.data && (
        <p>
          {r.data.employee.firstName} {r.data.employee.lastName} · {r.data.employee.email} ·{' '}
          {r.data.employee.organizationName}
          {!r.data.employee.isActive && ' · Доступ отключён'}
        </p>
      )}
      <div className="actions" role="tablist" aria-label="Раздел отчёта">
        <button
          className="button button-outline"
          role="tab"
          aria-selected={tab === 'learning'}
          onClick={() => setTab('learning')}
        >
          Обучение и диагностика
        </button>
        <button
          className="button button-outline"
          role="tab"
          aria-selected={tab === 'practice'}
          onClick={() => setTab('practice')}
        >
          Практика переговоров
        </button>
      </div>
      {tab === 'learning' ? (
        <>
          <LearningFilters employee={false} />
          {!r.data ? (
            <Loading error={r.error} retry={r.retry} />
          ) : (
            <>
              <LearningCards m={r.data.metrics} />
              <AssignmentTable rows={r.data.assignments.items} own={own} />
              <NextPage next={r.data.assignments.nextOffset} />
            </>
          )}
        </>
      ) : (
        <SalesPanel
          key={params.get('programId') ?? 'all'}
          own={own}
          employeeId={own ? undefined : id}
          initialProgram={params.get('programId') ?? undefined}
        />
      )}
    </>
  );
}
function Trend({ rows }: { rows: SalesSession[] }) {
  const points = rows
    .filter((r) => r.status === 'completed' && r.evaluationStatus === 'completed' && r.scorePercent !== null)
    .sort((a, b) => Date.parse(a.startedAtUtc) - Date.parse(b.startedAtUtc));
  if (!points.length) return <p>На этой странице нет успешно оценённых тренировок.</p>;
  const mixed = new Set(points.map((p) => p.employeeId + ':' + p.assignmentId)).size > 1;
  const first = Date.parse(points[0].startedAtUtc);
  const last = Date.parse(points[points.length - 1].startedAtUtc);
  const xy = points.map((p) => ({
    p,
    x: first === last ? 320 : 42 + ((Date.parse(p.startedAtUtc) - first) / (last - first)) * 556,
    y: 180 - p.scorePercent! * 1.5,
  }));
  return (
    <>
      <svg
        className="report-chart"
        viewBox="0 0 640 220"
        role="img"
        aria-label="Динамика оценок переговоров по датам"
      >
        <line x1="42" y1="30" x2="42" y2="180" stroke="#11263f" />
        <line x1="42" y1="180" x2="600" y2="180" stroke="#11263f" />
        <text x="3" y="35">
          100%
        </text>
        <text x="10" y="183">
          0%
        </text>
        {points.length > 1 && !mixed && (
          <polyline
            points={xy.map((v) => `${v.x},${v.y}`).join(' ')}
            fill="none"
            stroke="#21b8b1"
            strokeWidth="3"
          />
        )}
        {xy.map((v) => (
          <circle key={v.p.id} cx={v.x} cy={v.y} r="5" fill="#11263f">
            <title>
              {date(v.p.startedAtUtc)} · {v.p.scorePercent}% · {v.p.employeeName} · {v.p.programTitle}
            </title>
          </circle>
        ))}
        <text x="42" y="210">
          {new Date(points[0].startedAtUtc).toLocaleDateString('ru-RU')}
        </text>
        <text x="480" y="210">
          {new Date(points[points.length - 1].startedAtUtc).toLocaleDateString('ru-RU')}
        </text>
      </svg>
      <p className="hint">
        Показаны только оценённые тренировки на текущей странице истории.
        {mixed && ' В выборке разные сотрудники или назначения: точки не соединены в персональную тенденцию.'}
        {points.length === 1 && ' Одна оценка не позволяет делать вывод о динамике навыков.'}
        {' Даты на графике отображаются в часовом поясе браузера; фильтры периода используют UTC.'}
      </p>
    </>
  );
}
function SalesView({ report }: { report: SalesReport }) {
  const m = report.metrics;
  return (
    <>
      <Cards
        values={[
          ['Тренировок', m.sessionCount],
          ['Диалогов завершено', m.completedCount],
          ['Успешно оценено', m.evaluatedCount],
          ['Ошибок оценивания', m.failedCount],
          ['Средняя оценка переговоров', metric(m.averageScore)],
          ['Лучший результат', metric(m.bestScore)],
          ['Последний результат', metric(m.latest?.scorePercent)],
        ]}
      />
      <p className="notice">
        Практика и теория показаны отдельно. Оценка ИИ — учебная обратная связь, не сертификация и не
        основание для кадровых решений. Средние учитывают только {m.evaluatedCount} успешно оценённых
        тренировок.
      </p>
      <section className="panel">
        <h2>Пять критериев переговоров</h2>
        <div className="report-criteria">
          {report.criteria.map((c) => (
            <article key={c.code}>
              <h3>{c.name}</h3>
              <strong>{metric(c.averageScore, '/5')}</strong>
              <p>Оценок: {c.sampleCount}</p>
              <p>
                {c.needsPractice === null
                  ? 'Недостаточно данных'
                  : c.needsPractice
                    ? 'Рекомендуется дополнительная практика'
                    : 'Средний балл не ниже порога внимания'}
              </p>
            </article>
          ))}
        </div>
        <p className="hint">
          Навык требует внимания при среднем ниже {report.weakSkillThreshold}/5 до округления. Отсутствие
          оценки не означает отсутствие навыка.
        </p>
      </section>
      <section className="panel">
        <h2>Последние сохранённые рекомендации</h2>
        {m.latest ? (
          <>
            <p>
              {date(m.latest.startedAtUtc)} · {m.latest.provider === 'Fake' ? 'Тестовый ИИ' : 'GroqCloud'}
            </p>
            <ul>
              {m.latest.result.recommendations.map((x, i) => (
                <li key={i}>{x}</li>
              ))}
            </ul>
            <Link to={'/simulator/sessions/' + m.latest.sessionId}>Открыть исходную тренировку</Link>
          </>
        ) : (
          <p>Оценённых тренировок пока нет. Рекомендации появятся после успешного оценивания.</p>
        )}
      </section>
      <section className="panel">
        <h2>Динамика переговоров</h2>
        <Trend rows={report.history.items} />
      </section>
      <section className="panel table-scroll">
        <h2>История тренировок</h2>
        {report.history.items.length === 0 ? (
          <p>Тренировок по выбранным фильтрам нет.</p>
        ) : (
          <table>
            <thead>
              <tr>
                <th>Дата тренировки</th>
                <th>Сценарий / программа / сотрудник</th>
                <th>Статус диалога</th>
                <th>Оценивание</th>
                <th>Результат</th>
                <th>Сообщений сотрудника</th>
              </tr>
            </thead>
            <tbody>
              {report.history.items.map((s) => (
                <tr key={s.id}>
                  <td>{date(s.startedAtUtc)}</td>
                  <td>
                    <Link to={'/simulator/sessions/' + s.id}>{s.scenarioTitle}</Link>
                    <p>{s.programTitle}</p>
                    <p>{s.employeeName}</p>
                  </td>
                  <td>{statuses[s.status]}</td>
                  <td>
                    {s.evaluationStatus === 'completed' && s.scorePercent !== null
                      ? 'Оценка сохранена'
                      : s.evaluationStatus === 'failed'
                        ? 'Не удалось оценить'
                        : 'Оценка отсутствует'}
                  </td>
                  <td>{metric(s.scorePercent)}</td>
                  <td>{s.messageCount}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </>
  );
}
function SalesPanel({
  own = false,
  employeeId,
  initialProgram,
}: {
  own?: boolean;
  employeeId?: string;
  initialProgram?: string;
}) {
  const [filters, setFilters] = useState(() => {
    const q = new URLSearchParams();
    if (initialProgram) q.set('programId', initialProgram);
    return q.toString();
  });
  const [offset, setOffset] = useState(0);
  const q = filters + '&offset=' + offset;
  const r = useReport(`${own}:${employeeId}:${q}`, () => reportsApi.sales(own, q, employeeId));
  const [choices, setChoices] = useState<{id: string; title: string}[]>([]);
  useEffect(() => { if (r.data) setChoices(r.data.scenarios); }, [r.data]);
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const f = new FormData(e.currentTarget);
    const p = new URLSearchParams();
    if (initialProgram) p.set('programId', initialProgram);
    for (const name of ['scenarioId', 'evaluationStatus']) if (f.get(name)) p.set(name, String(f.get(name)));
    for (const name of ['fromUtc', 'toUtc']) if (f.get(name)) p.set(name, String(f.get(name)) + 'T00:00:00Z');
    setOffset(0);
    setFilters(p.toString());
  }
  return (
    <>
      <form className="panel report-filters" onSubmit={submit}>
        <label>
          Сценарий
          <select name="scenarioId" aria-label="Сценарий">
            <option value="">Все сценарии</option>
            {choices.map((s) => (
              <option key={s.id} value={s.id}>
                {s.title}
              </option>
            ))}
          </select>
        </label>
        <label>
          Оценивание
          <select name="evaluationStatus" aria-label="Оценивание">
            <option value="">Все состояния</option>
            <option value="notStarted">Оценка отсутствует</option>
            <option value="failed">Ошибка оценивания</option>
            <option value="completed">Оценка сохранена</option>
          </select>
        </label>
        <label>
          Начало периода (UTC)
          <input type="date" name="fromUtc" />
        </label>
        <label>
          Конец периода, не включая (UTC)
          <input type="date" name="toUtc" />
        </label>
        <button className="button button-outline">Применить фильтры практики</button>
      </form>
      {!r.data ? (
        <Loading error={r.error} retry={r.retry} />
      ) : (
        <>
          <SalesView report={r.data} />
          <div className="actions">
            {offset > 0 && (
              <button className="button button-outline" onClick={() => setOffset(0)}>
                Первая страница тренировок
              </button>
            )}
            {r.data.history.nextOffset !== null && (
              <button
                className="button button-outline"
                onClick={() => setOffset(r.data!.history.nextOffset!)}
              >
                Следующие тренировки
              </button>
            )}
          </div>
        </>
      )}
    </>
  );
}
export function SalesReportPage() {
  const [params] = useSearchParams();
  return (
    <>
      <Link to="/reports">← Аналитика</Link>
      <h1>Аналитика переговоров</h1>
      <LearningFilters status={false} />
      <SalesPanel
        key={params.toString()}
        employeeId={params.get('employeeId') ?? undefined}
        initialProgram={params.get('programId') ?? undefined}
      />
    </>
  );
}
export function AssignmentReportPage({ own = false }: { own?: boolean }) {
  const { id = '' } = useParams();
  const [params] = useSearchParams();
  const q = params.toString();
  const r = useReport(`${own}:${id}:${q}`, () => reportsApi.assignment(id, own, q));
  const [tab, setTab] = useState<'learning' | 'practice'>('learning');
  return (
    <>
      <Link to={own ? '/my-results' : '/reports'}>← {own ? 'Мои результаты' : 'Аналитика'}</Link>
      {!r.data ? (
        <Loading error={r.error} retry={r.retry} />
      ) : (
        <>
          <h1>{r.data.program.title}</h1>
          <p>
            {r.data.employee.firstName} {r.data.employee.lastName} ·{' '}
            {statuses[r.data.learning.assignment.status]} · Прогресс{' '}
            {metric(r.data.learning.assignment.progressPercent)}
          </p>
          <p>
            Назначена: {date(r.data.learning.assignment.assignedAtUtc)}. Завершена:{' '}
            {date(r.data.learning.assignment.completedAtUtc)}.
          </p>
          <div className="actions" role="tablist" aria-label="Раздел отчёта назначения">
            <button
              role="tab"
              className="button button-outline"
              aria-selected={tab === 'learning'}
              onClick={() => setTab('learning')}
            >
              Диагностика и уроки
            </button>
            <button
              role="tab"
              className="button button-outline"
              aria-selected={tab === 'practice'}
              onClick={() => setTab('practice')}
            >
              История переговоров
            </button>
          </div>
          {tab === 'practice' ? (
            <>
              <SalesView report={r.data.sales} />
              <NextPage next={r.data.sales.history.nextOffset} />
            </>
          ) : (
            <>
              <section className="panel">
                <h2>Входная диагностика</h2>
                {r.data.learning.assignment.diagnosticScorePercent === null ? (
                  <p>Диагностика ещё не пройдена.</p>
                ) : (
                  <>
                    <p>
                      Результат диагностики: {metric(r.data.learning.assignment.diagnosticScorePercent)} ·{' '}
                      {date(r.data.learning.assignment.diagnosticCompletedAtUtc)}
                    </p>
                    <ul>
                      {r.data.learning.diagnosticTopics.map((topic) => (
                        <li key={topic.lessonId}>
                          {topic.title} — {topic.scorePercent}% ·{' '}
                          {topic.priority ? 'Приоритетная тема для изучения' : 'Есть первоначальные знания'}
                        </li>
                      ))}
                    </ul>
                  </>
                )}
              </section>
              <section className="panel table-scroll">
                <h2>Прогресс по урокам</h2>
                <table>
                  <thead>
                    <tr>
                      <th>Урок</th>
                      <th>Статус</th>
                      <th>Лучший результат</th>
                      <th>Попыток</th>
                      <th>Успешно пройден</th>
                    </tr>
                  </thead>
                  <tbody>
                    {r.data.learning.lessons.map((l) => (
                      <tr key={l.id}>
                        <td>{l.title}</td>
                        <td>{statuses[l.status]}</td>
                        <td>{metric(l.bestScorePercent)}</td>
                        <td>{l.attemptsUsed}</td>
                        <td>{date(l.passedAtUtc)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </section>
              <section className="panel table-scroll">
                <h2>История попыток тестов</h2>
                {r.data.learning.attempts.length === 0 ? (
                  <p>Попыток тестирования пока нет.</p>
                ) : (
                  <table>
                    <thead>
                      <tr>
                        <th>Урок</th>
                        <th>Попытка</th>
                        <th>Дата</th>
                        <th>Баллы</th>
                        <th>Результат</th>
                      </tr>
                    </thead>
                    <tbody>
                      {r.data.learning.attempts.map((a) => (
                        <tr key={a.lessonId + ':' + a.number}>
                          <td>{r.data!.program.lessons.find((l) => l.id === a.lessonId)?.title}</td>
                          <td>{a.number}</td>
                          <td>{date(a.submittedAtUtc)}</td>
                          <td>{metric(a.scorePercent)}</td>
                          <td>{a.passed ? 'Пройден' : 'Не пройден'}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </section>
            </>
          )}
        </>
      )}
    </>
  );
}
