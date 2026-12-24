import { ConfirmationDialog } from "../../shared/Feedback";
import { useUnsavedChanges } from "../../shared/useUnsavedChanges";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { ApiError, problemMessage } from "../../shared/api";
import { useSession } from "../../app/Session";
import {
  documentsApi,
  type KnowledgeDocument,
} from "../knowledge/documentsApi";
import {
  simulatorApi,
  type Scenario,
  type AvailableScenario,
  type SimulationSession,
  type SimulationPage,
} from "./simulatorApi";
const labels: Record<string, string> = {
  draft: "Черновик",
  active: "Активен",
  archived: "В архиве",
  completed: "Завершено",
  abandoned: "Прервано",
  notStarted: "Ожидает оценивания",
  failed: "Ошибка оценивания",
};
const date = (x: string) => new Date(x).toLocaleString("ru-RU");
const names: Record<string, string> = {
  NeedsDiscovery: "Выявление потребностей",
  ProductPresentation: "Презентация продукта",
  ObjectionHandling: "Работа с возражениями",
  ArgumentAccuracy: "Корректность аргументации",
  Closing: "Завершение переговоров",
};

export function ScenarioList() {
  const [page, setPage] = useState<SimulationPage<Scenario> | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let active = true;
    simulatorApi
      .scenarios()
      .then((p) => {
        if (active) setPage(p);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, []);
  async function more() {
    if (page?.nextOffset == null || busy) return;
    setBusy(true);
    try {
      const p = await simulatorApi.scenarios(page.nextOffset);
      setPage({ items: [...page.items, ...p.items], nextOffset: p.nextOffset });
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <div className="page-intro">
        <h1>Сценарии переговоров</h1>
        <p>
          Опишите клиента и цель переговоров. При необходимости добавьте
          корпоративные документы.
        </p>
        <Link className="button button-primary" to="/simulator/scenarios/new">
          Создать сценарий
        </Link>{" "}
        <Link to="/simulator/results">Результаты тренировок</Link>
      </div>
      {error && (
        <p className="notice error" role="alert">
          {error}
        </p>
      )}
      {!page && !error && <p role="status">Загрузка…</p>}
      {page?.items.length === 0 && (
        <p className="panel empty">Сценариев пока нет.</p>
      )}
      {page?.items.map((s) => (
        <section className="panel" key={s.id}>
          <h2>{s.title}</h2>
          <p>{s.description}</p>
          <p>{labels[s.status]}</p>
          <Link to={"/simulator/scenarios/" + s.id}>Открыть сценарий</Link>
        </section>
      ))}
      {page?.nextOffset != null && (
        <button
          className="button button-outline"
          disabled={busy}
          onClick={() => void more()}
        >
          Загрузить ещё
        </button>
      )}
    </>
  );
}
const blank: Scenario = {
  id: "",
  documentIds: [],
  customerNeeds: "",
  status: "draft",
  version: 0,
  title: "",
  description: "",
  employeeGoal: "",
  customerRole: "",
  situation: "",
  customerBehavior: "",
  objections: [""],
  openingMessage: "",
};
export function ScenarioEditor() {
  const { id } = useParams();
  const navigate = useNavigate();
  const [value, setValue] = useState<Scenario>({ ...blank });
  const [documents, setDocuments] = useState<KnowledgeDocument[]>([]);
  const [dirty, setDirty] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(!id);
  const [success, setSuccess] = useState("");
  const [archiveConfirm, setArchiveConfirm] = useState(false);
  const allowNavigation = useUnsavedChanges(dirty || busy);
  const lock = useRef(false);
  useEffect(() => {
    setValue({ ...blank });
    setLoaded(!id);
    setDirty(false);
    setError("");
    setSuccess("");
    setArchiveConfirm(false);
    const controller = new AbortController();
    let active = true;
    (async () => {
      const rows: KnowledgeDocument[] = [];
      let cursor: string | null = null;
      do {
        const page = await documentsApi.list(
          controller.signal,
          cursor ?? undefined,
        );
        rows.push(...page.items);
        cursor = page.nextCursor;
      } while (cursor && active);
      if (active) setDocuments(rows);
      if (id) {
        const s = await simulatorApi.scenario(id);
        if (active) {
          setValue(s);
          setDirty(false);
          setLoaded(true);
        }
      }
    })().catch((e) => {
      if (active) setError(problemMessage(e));
    });
    return () => {
      active = false;
      controller.abort();
    };
  }, [id]);
  async function action(kind: "save" | "activate" | "archive") {
    if (lock.current) return;
    const objections = value.objections.map((x) => x.trim()).filter(Boolean);
    if (
      kind === "save" &&
      (objections.length === 0 ||
        objections.length > 5 ||
        objections.some((x) => x.length > 300))
    ) {
      setError("Укажите от одного до пяти возражений, каждое до 300 символов.");
      return;
    }
    lock.current = true;
    setBusy(true);
    setError("");
    setSuccess("");
    try {
      const s =
        kind === "save"
          ? await simulatorApi.save({ ...value, objections }, id)
          : kind === "activate"
            ? await simulatorApi.activate(value)
            : await simulatorApi.archive(value);
      setValue(s);
      setDirty(false);
      setSuccess(
        kind === "save"
          ? "Сценарий сохранён."
          : kind === "activate"
            ? "Сценарий активирован и доступен сотрудникам."
            : "Сценарий архивирован.",
      );
      setArchiveConfirm(false);
      if (!id) {
        allowNavigation();
        navigate("/simulator/scenarios/" + s.id, { replace: true });
      }
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  const fields: {
    key:
      | "title"
      | "description"
      | "employeeGoal"
      | "customerRole"
      | "situation"
      | "customerBehavior"
      | "customerNeeds"
      | "openingMessage";
    label: string;
    max: number;
  }[] = [
    { key: "title", label: "Название", max: 160 },
    { key: "description", label: "Описание", max: 600 },
    { key: "employeeGoal", label: "Цель сотрудника", max: 800 },
    { key: "customerRole", label: "Роль клиента", max: 400 },
    { key: "situation", label: "Ситуация", max: 1200 },
    { key: "customerBehavior", label: "Характер клиента", max: 800 },
    { key: "customerNeeds", label: "Потребности клиента", max: 800 },
    { key: "openingMessage", label: "Начальная реплика", max: 1000 },
  ];
  return (
    <>
      <Link to="/simulator/scenarios">← Сценарии</Link>
      <h1>{id ? value.title || "Сценарий" : "Новый сценарий"}</h1>
      {success && (
        <p className="notice success" role="status">
          {success}
        </p>
      )}
      {archiveConfirm && (
        <ConfirmationDialog
          title="Архивировать сценарий?"
          busy={busy}
          action="Архивировать"
          cancel={() => setArchiveConfirm(false)}
          confirm={() => void action("archive")}
        >
          <p>
            Новые тренировки по этому сценарию станут недоступны. История
            сохранится.
          </p>
        </ConfirmationDialog>
      )}
      {error && (
        <p role="alert" className="notice error">
          {error}
        </p>
      )}
      {!loaded && !error && <p role="status">Загрузка…</p>}
      {loaded && (
        <form
          className="form"
          onSubmit={(e) => {
            e.preventDefault();
            void action("save");
          }}
        >
          <p role="status">{labels[value.status]}</p>
          <fieldset
            className="panel form"
            disabled={busy || value.status !== "draft"}
          >
            <legend>Условия переговоров</legend>
            <fieldset className="designer-fieldset">
              <legend>Документы для контекста</legend>
              <p className="hint">
                Выберите до пяти документов. ИИ использует только выбранные
                материалы; слишком большой текст будет отклонён без обрезания.
              </p>
              {documents.length === 0 && (
                <p>
                  Документов пока нет.{" "}
                  <Link to="/documents">Открыть базу знаний</Link>
                </p>
              )}
              {value.documentIds.some(
                (id) => !documents.some((d) => d.id === id),
              ) && (
                <p className="notice warning">
                  Некоторые источники удалены или недоступны. Снимите их выбор
                  перед сохранением.
                </p>
              )}
              {[
                ...documents.map((d) => ({ id: d.id, name: d.fileName })),
                ...value.documentIds
                  .filter((id) => !documents.some((d) => d.id === id))
                  .map((id) => ({ id, name: "Недоступный документ" })),
              ].map((d) => (
                <label className="designer-check" key={d.id}>
                  <input
                    type="checkbox"
                    checked={value.documentIds.includes(d.id)}
                    disabled={
                      !value.documentIds.includes(d.id) &&
                      value.documentIds.length >= 5
                    }
                    onChange={(e) => {
                      setDirty(true);
                      setValue((v) => ({
                        ...v,
                        documentIds: e.target.checked
                          ? [...v.documentIds, d.id]
                          : v.documentIds.filter((id) => id !== d.id),
                      }));
                    }}
                  />
                  {d.name}
                </label>
              ))}
              <p className="hint">
                Выбрано {value.documentIds.length} из 5. Без документов клиент
                опирается на описание ситуации.
              </p>
            </fieldset>
            {fields.map((f) => (
              <label key={f.key}>
                {f.label}
                <textarea
                  required
                  aria-label={f.label}
                  maxLength={f.max}
                  value={value[f.key]}
                  onChange={(e) => {
                    setDirty(true);
                    setValue((v) => ({ ...v, [f.key]: e.target.value }));
                  }}
                  rows={f.key === "situation" ? 4 : 2}
                />
              </label>
            ))}
            <label>
              Типичные возражения (одно на строку, до пяти)
              <textarea
                required
                rows={4}
                value={value.objections.join("\n")}
                onChange={(e) => {
                  setDirty(true);
                  setValue((v) => ({
                    ...v,
                    objections: e.target.value.split("\n"),
                  }));
                }}
              />
            </label>
            <p className="hint">
              Каждое возражение — до 300 символов. Активный сценарий нельзя
              редактировать.
            </p>
          </fieldset>
          {dirty && id && (
            <p className="hint">Перед активацией сохраните изменения.</p>
          )}
          <div className="actions">
            {value.status === "draft" && (
              <button className="button button-primary" disabled={busy}>
                Сохранить сценарий
              </button>
            )}
            {id && value.status === "draft" && (
              <button
                type="button"
                className="button button-outline"
                disabled={busy || dirty}
                onClick={() => void action("activate")}
              >
                Активировать сценарий
              </button>
            )}
            {id && value.status !== "archived" && (
              <button
                type="button"
                className="button button-outline"
                disabled={busy}
                onClick={() => setArchiveConfirm(true)}
              >
                Архивировать сценарий
              </button>
            )}
          </div>
        </form>
      )}
    </>
  );
}

function SessionCards({ rows }: { rows: SimulationSession[] }) {
  return (
    <>
      {rows.map((s) => (
        <article className="panel" key={s.id}>
          <h3>{s.title}</h3>
          <p>
            {s.employeeName} · {date(s.startedAtUtc)} · {labels[s.status]} ·{" "}
            {s.messages.filter((m) => m.role === "employee").length} сообщений
            сотрудника
          </p>
          <p>
            {s.evaluation
              ? `Результат: ${s.evaluation.scorePercent}%`
              : labels[s.evaluationStatus]}
          </p>
          <Link to={"/simulator/sessions/" + s.id}>Открыть тренировку</Link>
        </article>
      ))}
    </>
  );
}
export function PracticeHome({
  conversations = false,
}: {
  conversations?: boolean;
}) {
  const navigate = useNavigate();
  const [scenarios, setScenarios] = useState<AvailableScenario[] | null>(null);
  const [history, setHistory] =
    useState<SimulationPage<SimulationSession> | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  useEffect(() => {
    let active = true;
    setError("");
    setScenarios(null);
    setHistory(null);
    simulatorApi
      .available()
      .then((s) => {
        if (active) setScenarios(s);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    simulatorApi
      .history()
      .then((h) => {
        if (active) setHistory(h);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, []);
  async function start(s: AvailableScenario) {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError("");
    const storageKey = `simulation-start:${s.id}`;
    const key = sessionStorage.getItem(storageKey) ?? crypto.randomUUID();
    sessionStorage.setItem(storageKey, key);
    try {
      const session = await simulatorApi.start(s.id, key);
      sessionStorage.removeItem(storageKey);
      navigate("/simulator/sessions/" + session.id);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  async function more() {
    if (history?.nextOffset == null || busy) return;
    setBusy(true);
    try {
      const p = await simulatorApi.history(history.nextOffset);
      setHistory({
        items: [...history.items, ...p.items],
        nextOffset: p.nextOffset,
      });
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <h1>{conversations ? "Переговоры" : "Тренировки"}</h1>
      <p>
        {conversations
          ? "Продолжайте активные переговоры или откройте сохранённую переписку."
          : "Выберите клиента, проведите переговоры и получите рекомендации по развитию навыков."}
      </p>
      {error && (
        <p role="alert" className="notice error">
          {error}
        </p>
      )}
      {!scenarios && !error && <p role="status">Загрузка…</p>}
      {scenarios?.length === 0 && (
        <p className="panel empty">Активных сценариев пока нет.</p>
      )}
      {scenarios
        ?.filter((s) => !conversations || s.activeSessionId)
        .map((s) => (
          <section className="panel" key={s.id}>
            <h2>{s.title}</h2>
            <p>{s.description}</p>
            <p>Цель: {s.employeeGoal}</p>
            <p>Осталось тренировок: {s.remainingSessions}</p>
            {s.activeSessionId ? (
              <Link
                className="button button-primary"
                to={"/simulator/sessions/" + s.activeSessionId}
              >
                Продолжить тренировку
              </Link>
            ) : (
              <button
                className="button button-primary"
                disabled={busy || s.remainingSessions === 0}
                onClick={() => void start(s)}
              >
                Начать тренировку
              </button>
            )}
          </section>
        ))}
      <h2>История тренировок</h2>
      {history?.items.length === 0 && <p>Тренировок пока нет.</p>}
      {history && <SessionCards rows={history.items} />}
      {history?.nextOffset != null && (
        <button
          className="button button-outline"
          disabled={busy}
          onClick={() => void more()}
        >
          Загрузить ещё
        </button>
      )}
    </>
  );
}
export function SimulationChat() {
  const { id = "" } = useParams();
  const { user } = useSession();
  const manager = user?.role === "manager";
  const [session, setSession] = useState<SimulationSession | null>(null);
  const [error, setError] = useState("");
  const [text, setText] = useState("");
  const [canEditPending, setCanEditPending] = useState(false);
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [pending, setPending] = useState<{ key: string; text: string } | null>(
    null,
  );
  const lock = useRef(false);
  const bottom = useRef<HTMLDivElement>(null);
  const messages = useRef<HTMLDivElement>(null);
  const nearBottom = useRef(true);
  const [operation, setOperation] = useState<"send" | "evaluation">("send");
  useUnsavedChanges(!!text.trim() || busy);
  useEffect(() => {
    let active = true;
    setSession(null);
    setError("");
    simulatorApi
      .session(id)
      .then((s) => {
        if (active) setSession(s);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    const saved = sessionStorage.getItem("simulation-message:" + id);
    if (saved) {
      try {
        const p = JSON.parse(saved) as { key: string; text: string };
        setPending(p);
        setText(p.text);
      } catch {
        sessionStorage.removeItem("simulation-message:" + id);
      }
    } else {
      setPending(null);
      setText("");
    }
    return () => {
      active = false;
    };
  }, [id]);
  useEffect(() => {
    const box = messages.current;
    if (box && nearBottom.current)
      box.scrollTo({
        top: box.scrollHeight,
        behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches
          ? "instant"
          : "smooth",
      });
  }, [session?.messages.length, busy]);
  async function send(e: FormEvent) {
    e.preventDefault();
    if (!session || lock.current || !text.trim()) return;
    lock.current = true;
    setBusy(true);
    setError("");
    setCanEditPending(false);
    setOperation("send");
    nearBottom.current = true;
    const message = pending ?? { key: crypto.randomUUID(), text: text.trim() };
    setPending(message);
    sessionStorage.setItem("simulation-message:" + id, JSON.stringify(message));
    try {
      setSession(await simulatorApi.send(id, message.key, message.text));
      setText("");
      setPending(null);
      sessionStorage.removeItem("simulation-message:" + id);
    } catch (e) {
      setError(problemMessage(e));
      setCanEditPending(e instanceof ApiError && [400, 422].includes(e.status));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  async function complete(retry: boolean) {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError("");
    setConfirm(false);
    setOperation("evaluation");
    try {
      setSession(
        await (retry ? simulatorApi.retry(id) : simulatorApi.complete(id)),
      );
    } catch (e) {
      setError(problemMessage(e));
      try {
        setSession(await simulatorApi.session(id));
      } catch {
        /* Preserve the original operation error. */
      }
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  if (!session)
    return (
      <p role={error ? "alert" : "status"}>{error || "Загрузка тренировки…"}</p>
    );
  const evaluation = session.evaluation;
  return (
    <>
      <Link to={manager ? "/simulator/results" : "/my-results"}>
        ← {manager ? "Результаты тренировок" : "История тренировок"}
      </Link>
      <div className="page-intro">
        <h1>{session.title}</h1>
        <p>Цель: {session.employeeGoal}</p>
        <p>
          {labels[session.status]} ·{" "}
          {session.provider === "Fake"
            ? "Тестовый ИИ · FakeLlmClient"
            : "GroqCloud"}
        </p>
        {manager && <p>{session.employeeName}</p>}
      </div>
      {error && (
        <p role="alert" className="notice error">
          {error}
        </p>
      )}
      {evaluation && (
        <section className="panel simulation-evaluation">
          <h2>Оценка переговоров: {evaluation.scorePercent}%</h2>
          <p>{evaluation.result.summary}</p>
          <p className="notice">
            Оценка ИИ — ориентировочная учебная обратная связь. Она не является
            сертификацией и основанием для кадровых решений.
          </p>
          {evaluation.result.criteria.map((c) => (
            <article key={c.code}>
              <h3>
                {names[c.code]}: {c.score}/5
              </h3>
              <p>{c.explanation}</p>
              <p>
                Примеры в переписке:{" "}
                {c.evidenceMessageNumbers.map((n) => (
                  <a key={n} href={"#message-" + n}>
                    #{n}{" "}
                  </a>
                ))}
              </p>
            </article>
          ))}
          {(
            [
              { key: "strengths", label: "Сильные стороны" },
              { key: "weaknesses", label: "Ошибки" },
              { key: "recommendations", label: "Рекомендации" },
            ] as const
          ).map((section) => (
            <div key={section.key}>
              <h3>{section.label}</h3>
              <ul>
                {evaluation.result[section.key].map((x, i) => (
                  <li key={i}>{x}</li>
                ))}
              </ul>
            </div>
          ))}
          {!manager && (
            <>
              <Link className="button button-primary" to="/practice">
                К тренировкам
              </Link>{" "}
              {session.remainingSessions > 0 && (
                <Link className="button button-outline" to="/practice">
                  Повторить тренировку
                </Link>
              )}
            </>
          )}
        </section>
      )}
      <section className="panel simulation-chat" aria-label="Переписка">
        <div className="panel-heading">
          <h2>Переговоры</h2>
          <span className="status inactive">Текстовый режим</span>
        </div>
        <p className="hint">Голосовой режим появится в следующем обновлении.</p>
        <div
          ref={messages}
          onScroll={() => {
            const box = messages.current;
            if (box)
              nearBottom.current =
                box.scrollHeight - box.scrollTop - box.clientHeight < 100;
          }}
          tabIndex={0}
          aria-label="История переговоров"
          className="simulation-messages"
          role="log"
          aria-live="polite"
        >
          {session.messages.map((m) => (
            <article
              id={"message-" + m.sequenceNumber}
              key={m.id}
              className={"simulation-bubble " + m.role}
            >
              <strong>
                {m.role === "employee" ? "Сотрудник" : "Клиент"} · #
                {m.sequenceNumber}
              </strong>
              <p>{m.content}</p>
              <small>{date(m.createdAtUtc)}</small>
            </article>
          ))}
          {busy && (
            <p role="status">
              {operation === "send"
                ? "ИИ обрабатывает запрос…"
                : "Оцениваем переговоры…"}
            </p>
          )}
          <div ref={bottom} />
        </div>
        {!manager && session.status === "active" && (
          <>
            <p>Осталось сообщений: {session.remainingMessages}</p>
            {session.remainingMessages === 0 && (
              <p className="notice">
                Лимит сообщений достигнут. Завершите переговоры, чтобы получить
                оценку.
              </p>
            )}
            <div className="actions">
              <button
                className="button button-outline"
                disabled
                title="Будет доступно после реализации голосового режима"
              >
                Микрофон · скоро
              </button>
              <span className="hint">Режим: текст</span>
            </div>
            <form className="form" onSubmit={send}>
              <label>
                Ваше сообщение
                <textarea
                  maxLength={session.maxMessageCharacters}
                  rows={4}
                  required
                  value={text}
                  disabled={
                    busy || !!pending || session.remainingMessages === 0
                  }
                  onChange={(e) => setText(e.target.value)}
                />
              </label>
              <p className="hint">
                {text.length}/{session.maxMessageCharacters} символов
              </p>
              <button
                className="button button-primary"
                disabled={
                  busy || !text.trim() || session.remainingMessages === 0
                }
              >
                {pending ? "Повторить отправку" : "Отправить сообщение"}
              </button>
            </form>
            {pending && (
              <p className="hint">
                При повторе отправляется то же сообщение; лишний ход не
                расходуется.
              </p>
            )}
            {pending && canEditPending && (
              <button
                className="button button-outline"
                disabled={busy}
                onClick={() => {
                  setPending(null);
                  setCanEditPending(false);
                  sessionStorage.removeItem("simulation-message:" + id);
                }}
              >
                Изменить неотправленное сообщение
              </button>
            )}

            <button
              className="button button-outline"
              disabled={busy || !!pending || session.messages.length < 3}
              onClick={() => setConfirm(true)}
            >
              Завершить переговоры
            </button>
            {confirm && (
              <div className="notice">
                <p>
                  Завершить диалог и получить оценку? Новые сообщения отправить
                  будет нельзя.
                </p>
                <button
                  className="button button-primary"
                  disabled={busy}
                  onClick={() => void complete(false)}
                >
                  Подтвердить завершение
                </button>{" "}
                <button
                  className="button button-outline"
                  onClick={() => setConfirm(false)}
                >
                  Продолжить диалог
                </button>
              </div>
            )}
          </>
        )}
        {!manager && session.status === "completed" && !evaluation && (
          <section>
            <h3>{labels[session.evaluationStatus]}</h3>
            <p>
              Переписка сохранена. Осталось попыток оценивания:{" "}
              {session.remainingEvaluationAttempts}.
            </p>
            {session.retryAfterUtc && (
              <p>Повтор доступен после {date(session.retryAfterUtc)}.</p>
            )}
            <button
              className="button button-primary"
              disabled={busy || session.remainingEvaluationAttempts === 0}
              onClick={() =>
                void complete(session.evaluationStatus === "failed")
              }
            >
              {session.evaluationStatus === "failed"
                ? "Повторить оценивание"
                : "Получить оценку"}
            </button>
          </section>
        )}
      </section>
    </>
  );
}
