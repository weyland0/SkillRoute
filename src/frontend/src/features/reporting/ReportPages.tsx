import { useEffect, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { api, problemMessage, type Employee } from "../../shared/api";
import { ErrorState, LoadingState } from "../../shared/Feedback";
import { reportsApi, type SalesReport } from "./reportsApi";
export const metric = (n: number | null | undefined, unit = "%") =>
  n == null
    ? "Нет данных"
    : new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 2 }).format(n) +
      unit;
const statuses: Record<string, string> = {
  active: "Идут переговоры",
  completed: "Завершено",
  abandoned: "Прервано",
  notStarted: "Ожидает оценки",
  failed: "Ошибка оценивания",
};
export function SalesReportPage({ own = false }: { own?: boolean }) {
  const [params, setParams] = useSearchParams();
  const query = params.toString();
  const [data, setData] = useState<SalesReport | null>(null);
  const [choices, setChoices] = useState<SalesReport["scenarios"]>([]);
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    let active = true;
    setData(null);
    setError("");
    reportsApi
      .sales(own, query)
      .then((d) => {
        if (active) {
          setData(d);
          setChoices((old) => [
            ...new Map([...old, ...d.scenarios].map((s) => [s.id, s])).values(),
          ]);
        }
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [own, query, revision]);
  useEffect(() => {
    if (own) return;
    let active = true;
    (async () => {
      const all: Employee[] = [];
      let offset: number | null = 0;
      while (offset !== null && active) {
        const page = await api.employees(offset);
        all.push(...page.items);
        offset = page.nextOffset;
      }
      if (active) setEmployees(all);
    })().catch((e) => {
      if (active) setError(problemMessage(e));
    });
    return () => {
      active = false;
    };
  }, [own]);
  function filter(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const f = new FormData(e.currentTarget);
    const next = new URLSearchParams();
    for (const key of [
      "scenarioId",
      "employeeId",
      "evaluationStatus",
      "fromUtc",
      "toUtc",
    ])
      if (f.get(key))
        next.set(
          key,
          String(f.get(key)) + (key.endsWith("Utc") ? "T00:00:00Z" : ""),
        );
    setParams(next);
  }
  function nextPage(offset: number) {
    const q = new URLSearchParams(params);
    if (offset) q.set("offset", String(offset));
    else q.delete("offset");
    setParams(q);
  }
  return (
    <>
      <div className="page-intro">
        <h1>{own ? "Мои результаты" : "Результаты переговоров"}</h1>
        <p>История тренировок, оценка навыков и сохранённые рекомендации.</p>
        <Link to={own ? "/practice" : "/simulator/scenarios"}>
          {own ? "К тренировкам" : "К сценариям"}
        </Link>
      </div>
      <form key={query} className="panel report-filters" onSubmit={filter}>
        <label>
          Сценарий
          <select
            name="scenarioId"
            defaultValue={params.get("scenarioId") ?? ""}
          >
            <option value="">Все сценарии</option>
            {choices.map((s) => (
              <option key={s.id} value={s.id}>
                {s.title}
              </option>
            ))}
          </select>
        </label>
        {!own && (
          <label>
            Сотрудник
            <select
              name="employeeId"
              defaultValue={params.get("employeeId") ?? ""}
            >
              <option value="">Все сотрудники</option>
              {employees.map((e) => (
                <option key={e.id} value={e.id}>
                  {e.firstName} {e.lastName}
                  {!e.isActive ? " (отключён)" : ""}
                </option>
              ))}
            </select>
          </label>
        )}
        <label>
          Оценивание
          <select
            name="evaluationStatus"
            defaultValue={params.get("evaluationStatus") ?? ""}
          >
            <option value="">Все результаты</option>
            {["notStarted", "completed", "failed"].map((s) => (
              <option key={s} value={s}>
                {s === "completed" ? "Успешно оценено" : statuses[s]}
              </option>
            ))}
          </select>
        </label>
        <label>
          С даты
          <input
            name="fromUtc"
            type="date"
            defaultValue={params.get("fromUtc")?.slice(0, 10) ?? ""}
          />
        </label>
        <label>
          До даты (не включая)
          <input
            name="toUtc"
            type="date"
            defaultValue={params.get("toUtc")?.slice(0, 10) ?? ""}
          />
        </label>
        <button className="button button-outline">Применить фильтры</button>
        <button
          type="button"
          className="button button-outline"
          onClick={() => setParams({})}
        >
          Сбросить
        </button>
      </form>
      {error && (
        <ErrorState error={error} retry={() => setRevision((x) => x + 1)} />
      )}
      {!data && !error && <LoadingState>Загружаем результаты…</LoadingState>}
      {data && (
        <>
          <div className="report-cards">
            {[
              ["Тренировок", data.metrics.sessionCount],
              ["Завершено", data.metrics.completedCount],
              ["Успешно оценено", data.metrics.evaluatedCount],
              ["Ошибка оценивания", data.metrics.failedCount],
              ["Средняя оценка", metric(data.metrics.averageScore)],
              ["Лучший результат", metric(data.metrics.bestScore)],
            ].map(([label, value]) => (
              <section className="panel report-card" key={label}>
                <h3>{label}</h3>
                <strong>{value}</strong>
              </section>
            ))}
          </div>
          <h2>Навыки переговоров</h2>
          <p className="hint">
            Оценки ИИ — обратная связь для тренировки. Нет оценки — нет данных.
            Порог внимания: ниже {data.weakSkillThreshold}/5.
          </p>
          <div className="report-criteria">
            {data.criteria.map((c) => (
              <article key={c.code}>
                <h3>{c.name}</h3>
                <p>
                  {metric(c.averageScore, "/5")} · Оценок: {c.sampleCount}
                </p>
                {c.needsPractice === true && <p>Стоит потренировать</p>}
              </article>
            ))}
          </div>
          {data.metrics.latest && (
            <section className="panel">
              <h2>Последние рекомендации</h2>
              <ul>
                {data.metrics.latest.result.recommendations.map((text, i) => (
                  <li key={i}>{text}</li>
                ))}
              </ul>
              <Link to={"/simulator/sessions/" + data.metrics.latest.sessionId}>
                Открыть оценку и переписку
              </Link>
              {data.metrics.latest.provider === "Fake" && (
                <p className="hint">Демонстрационная оценка FakeLlmClient.</p>
              )}
            </section>
          )}
          <h2>История тренировок</h2>
          {data.history.items.length === 0 ? (
            <p className="panel empty">
              Тренировок по выбранным условиям пока нет.
            </p>
          ) : (
            <div className="panel table-scroll">
              <table>
                <thead>
                  <tr>
                    <th>Сценарий</th>
                    {!own && <th>Сотрудник</th>}
                    <th>Начало</th>
                    <th>Статус</th>
                    <th>Оценка</th>
                  </tr>
                </thead>
                <tbody>
                  {data.history.items.map((s) => (
                    <tr key={s.id}>
                      <td>
                        <Link to={"/simulator/sessions/" + s.id}>
                          {s.scenarioTitle || "Переговоры"}
                        </Link>
                      </td>
                      {!own && <td>{s.employeeName}</td>}
                      <td>
                        {new Date(s.startedAtUtc).toLocaleString("ru-RU")}
                      </td>
                      <td>
                        {statuses[s.status]} ·{" "}
                        {s.evaluationStatus === "completed"
                          ? "Оценено"
                          : statuses[s.evaluationStatus]}
                      </td>
                      <td>{metric(s.scorePercent)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <div className="actions">
            {params.has("offset") && (
              <button
                className="button button-outline"
                onClick={() => nextPage(0)}
              >
                В начало списка
              </button>
            )}
            {data.history.nextOffset !== null && (
              <button
                className="button button-outline"
                onClick={() => nextPage(data.history.nextOffset!)}
              >
                Следующая страница
              </button>
            )}
          </div>
        </>
      )}
    </>
  );
}
