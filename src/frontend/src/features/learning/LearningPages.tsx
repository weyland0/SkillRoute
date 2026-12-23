import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api, problemMessage, type Employee } from '../../shared/api';
import { programsApi, type ProgramSummary } from '../designer/programsApi';
import { useSession } from '../../app/Session';
import { learningApi, type Assignment, type Page, type Quiz, type Lesson } from './learningApi';
const status: Record<string, string> = {
  notStarted: 'Не начато',
  inProgress: 'В процессе',
  completed: 'Завершено',
  passed: 'Пройден',
};
const date = (value: string) => new Date(value).toLocaleString('ru-RU');

export function LearningList() {
  const { user } = useSession();
  const manager = user?.role === 'manager';
  const [page, setPage] = useState<Page | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [filters, setFilters] = useState('');
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [programs, setPrograms] = useState<ProgramSummary[]>([]);
  useEffect(() => {
    if (!manager) return;
    const controller = new AbortController();
    let active = true;
    (async () => {
      const staff: Employee[] = [];
      let offset: number | null = 0;
      while (offset !== null && active) {
        const result = await api.employees(offset);
        staff.push(...result.items);
        offset = result.nextOffset;
      }
      const courses: ProgramSummary[] = [];
      let cursor: string | null = null;
      do {
        const result = await programsApi.list('published', cursor, controller.signal);
        courses.push(...result.items);
        cursor = result.nextCursor;
      } while (cursor && active);
      if (active) {
        setEmployees(staff);
        setPrograms(courses);
      }
    })().catch((e) => {
      if (active) setError(problemMessage(e));
    });
    return () => {
      active = false;
      controller.abort();
    };
  }, [manager]);
  useEffect(() => {
    let active = true;
    setPage(null);
    setError('');
    learningApi
      .list(manager, 0, filters)
      .then((p) => {
        if (active) setPage(p);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [manager, filters]);
  async function more() {
    if (page?.nextOffset == null || busy) return;
    setBusy(true);
    try {
      const next = await learningApi.list(manager, page.nextOffset, filters);
      setPage({ items: [...page.items, ...next.items], nextOffset: next.nextOffset });
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <div className="page-intro">
        <h1>{manager ? 'Назначения обучения' : 'Мои программы'}</h1>
        <p>
          Здравствуйте, {user?.firstName}.{' '}
          {manager
            ? 'Прогресс обучения вашей команды.'
            : 'Начните с диагностики и продолжайте обучение в своём темпе.'}
        </p>
      </div>
      {manager && (
        <form
          className="panel form"
          onSubmit={(e) => {
            e.preventDefault();
            const f = new FormData(e.currentTarget);
            const q = new URLSearchParams();
            if (f.get('program')) q.set('learningProgramId', String(f.get('program')));
            if (f.get('employee')) q.set('employeeId', String(f.get('employee')));
            setFilters('&' + q);
          }}
        >
          <label>
            Программа
            <select name="program">
              <option value="">Все программы</option>
              {programs.map((p) => (
                <option value={p.id} key={p.id}>
                  {p.title}
                </option>
              ))}
            </select>
          </label>
          <label>
            Сотрудник
            <select name="employee">
              <option value="">Все сотрудники</option>
              {employees.map((e) => (
                <option value={e.id} key={e.id}>
                  {e.firstName} {e.lastName}
                </option>
              ))}
            </select>
          </label>
          <button className="button button-outline">Применить фильтры</button>
        </form>
      )}
      {error && (
        <p className="notice error" role="alert">
          {error}
        </p>
      )}
      {!page && !error && <p role="status">Загрузка…</p>}
      {page?.items.length === 0 && (
        <p className="panel empty">
          {manager
            ? 'Назначений пока нет. Откройте опубликованную программу и назначьте её сотрудникам.'
            : 'Вам пока не назначены программы. Они появятся здесь после назначения руководителем.'}
        </p>
      )}
      {page?.items.map((a) => (
        <section className="panel" key={a.id}>
          <h2>{a.title}</h2>
          <p>{a.description}</p>
          {manager && <p>{a.employeeName}</p>}
          <p>
            {a.lessons.length} уроков · Назначено {date(a.assignedAtUtc)}
          </p>
          <p>
            {status[a.status]} · {a.progressPercent}%
          </p>
          <progress value={a.progressPercent} max={100} aria-label="Прогресс обучения" />
          <p>
            <Link className="button button-primary" to={(manager ? '/assignments/' : '/learning/') + a.id}>
              {manager || a.status === 'completed'
                ? 'Результаты'
                : a.status === 'notStarted'
                  ? 'Начать'
                  : 'Продолжить'}
            </Link>
          </p>
        </section>
      ))}
      {page?.nextOffset != null && (
        <button className="button button-outline" disabled={busy} onClick={() => void more()}>
          Загрузить ещё
        </button>
      )}
    </>
  );
}

export function AssignmentDetails() {
  const { id = '' } = useParams();
  const { user } = useSession();
  const manager = user?.role === 'manager';
  const [a, setA] = useState<Assignment | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    setA(null);
    setError('');
    learningApi
      .get(manager, id)
      .then((a) => {
        if (active) setA(a);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [id, manager]);
  if (!a) return <p role={error ? 'alert' : 'status'}>{error || 'Загрузка…'}</p>;
  const next = a.recommendations.find(
    (r) => a.lessons.find((l) => l.lessonId === r.lessonId)?.status !== 'passed',
  );
  return (
    <>
      <Link to={manager ? '/assignments' : '/'}>← Все программы</Link>
      <div className="page-intro">
        <h1>{a.title}</h1>
        <p>{a.description}</p>
        {manager && <p>{a.employeeName}</p>}
      </div>
      <section className="panel">
        <h2>
          {status[a.status]} · {a.progressPercent}%
        </h2>
        <p>
          Пройдено {a.lessons.filter((l) => l.status === 'passed').length} из {a.lessons.length} уроков
        </p>
        <progress value={a.progressPercent} max={100} aria-label="Прогресс" />
        <ul>
          {a.learningObjectives.map((o) => (
            <li key={o}>{o}</li>
          ))}
        </ul>
        {a.completedAtUtc && <p className="notice success">Обучение завершено {date(a.completedAtUtc)}</p>}
      </section>
      <section className="panel">
        <h2>Входная диагностика</h2>
        {a.diagnosticScorePercent === null ? (
          <>
            <p>Перед уроками пройдите короткую диагностику.</p>
            {!manager && (
              <Link className="button button-primary" to={`/learning/${id}/diagnostic`}>
                Начать диагностику
              </Link>
            )}
          </>
        ) : (
          <>
            <p>Результат: {a.diagnosticScorePercent}%. Это ориентировочная оценка знаний.</p>
            <h3>Рекомендованный порядок изучения</h3>
            <ol>
              {a.recommendations.map((r) => (
                <li key={r.lessonId}>
                  <strong>
                    {r.title} — {r.diagnosticPercent}%
                  </strong>
                  <p>{r.recommendationText}</p>
                </li>
              ))}
            </ol>
            {!manager && next && (
              <Link className="button button-primary" to={`/learning/${id}/lessons/${next.lessonId}`}>
                Следующий урок: {next.title}
              </Link>
            )}
          </>
        )}
      </section>
      <section className="panel">
        <h2>Уроки</h2>
          <p><Link to={(manager ? '/reports' : '/my-results') + '/assignments/' + id}>Отчёт по назначению</Link></p>
          {!manager && a.diagnosticScorePercent !== null && <p><Link className="button button-outline" to={`/learning/${id}/simulator`}>Практические тренировки</Link></p>}
        {a.lessons.map((l) => (
          <div key={l.lessonId}>
            <h3>{l.title}</h3>
            <p>
              {status[l.status]} · Лучший результат {l.bestScorePercent}% · Попытки {l.attemptsUsed}/
              {a.maxAttempts}
            </p>
            {!manager && a.diagnosticScorePercent !== null && (
              <Link to={`/learning/${id}/lessons/${l.lessonId}`}>Открыть урок</Link>
            )}
          </div>
        ))}
      </section>
      <section className="panel">
        <h2>История тестирования</h2>
        {a.attempts.length === 0 && <p>Попыток пока нет.</p>}
        {a.attempts.map((t) => (
          <article key={t.id}>
            <h3>
              {a.lessons.find((l) => l.lessonId === t.lessonId)?.title} · Попытка {t.attemptNumber}
            </h3>
            <p>
              {date(t.submittedAtUtc)} · {t.scorePercent}% · {t.isPassed ? 'Пройден' : 'Не пройден'}
            </p>
          </article>
        ))}
      </section>
    </>
  );
}

export function LessonPage() {
  const { id = '', lessonId = '' } = useParams();
  const [lesson, setLesson] = useState<Lesson | null>(null);
  const [a, setA] = useState<Assignment | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    setLesson(null);
    setError('');
    Promise.all([learningApi.lesson(id, lessonId), learningApi.get(false, id)])
      .then(([l, a]) => {
        if (active) {
          setLesson(l);
          setA(a);
        }
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [id, lessonId]);
  const progress = a?.lessons.find((l) => l.lessonId === lessonId);
  const attempts = a?.attempts.filter((t) => t.lessonId === lessonId) ?? [];
  return (
    <>
      <Link to={`/learning/${id}`}>← К программе</Link>
      {error && <p role="alert">{error}</p>}
      {!lesson && !error && <p role="status">Загрузка…</p>}
      {lesson && (
        <section className="panel">
          <h1>{lesson.title}</h1>
          <p>{status[progress?.status ?? 'notStarted']}</p>
          <div className="lesson-content">{lesson.content}</div>
          <p>
            Проходной балл: {a?.passPercent}%. Осталось попыток: {(a?.maxAttempts ?? 3) - attempts.length}.
          </p>
          {progress?.status !== 'passed' && attempts.length < (a?.maxAttempts ?? 3) && (
            <Link className="button button-primary" to={`/learning/${id}/lessons/${lessonId}/quiz`}>
              Пройти тест
            </Link>
          )}
          {progress?.status !== 'passed' && attempts.length >= (a?.maxAttempts ?? 3) && (
            <p className="notice">Попытки исчерпаны.</p>
          )}
        </section>
      )}
      {lesson &&
        attempts.map((t) => (
          <section className="panel" key={t.id}>
            <h2>
              Попытка {t.attemptNumber}: {t.scorePercent}% — {t.isPassed ? 'Пройден' : 'Не пройден'}
            </h2>
            <p>
              {t.correctAnswersCount} из {t.totalQuestionsCount} правильных ответов
            </p>
            {t.answers.map((answer) => {
              const q = lesson.questions.find((q) => q.id === answer.questionId);
              return (
                <div key={answer.questionId}>
                  <h3>{q?.text}</h3>
                  <p>
                    {answer.isCorrect ? 'Верно' : 'Неверно'}. Ваш ответ:{' '}
                    {q?.options[answer.selectedOptionIndex]}
                  </p>
                  <p>Правильный ответ: {q?.options[answer.correctOptionIndex]}</p>
                  <p>{answer.explanation}</p>
                </div>
              );
            })}
          </section>
        ))}
    </>
  );
}

export function QuizPage() {
  const { id = '', lessonId } = useParams();
  const navigate = useNavigate();
  const [quiz, setQuiz] = useState<Quiz | null>(null);
  const [answers, setAnswers] = useState<Record<string, number>>({});
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [submitted, setSubmitted] = useState(false);
  const lock = useRef(false);
  const storageKey = `learning-attempt:${id}:${lessonId ?? 'diagnostic'}`;
  const key = useRef('');
  useEffect(() => {
    let active = true;
    setQuiz(null);
    setSubmitted(false);
    setAnswers({});
    setError('');
    key.current = sessionStorage.getItem(storageKey) || crypto.randomUUID();
    sessionStorage.setItem(storageKey, key.current);
    const pending = sessionStorage.getItem(storageKey + ':pending');
    if (pending) {
      try {
        const saved = JSON.parse(pending) as { quiz: Quiz; answers: Record<string, number> };
        setSubmitted(true);
        setQuiz(saved.quiz);
        setAnswers(saved.answers);
        return () => {
          active = false;
        };
      } catch {
        sessionStorage.removeItem(storageKey + ':pending');
      }
    }
    learningApi
      .quiz(id, lessonId)
      .then((q) => {
        if (active) setQuiz(q);
      })
      .catch((e) => {
        if (active) setError(problemMessage(e));
      });
    return () => {
      active = false;
    };
  }, [id, lessonId, storageKey]);
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!quiz || lock.current) return;
    lock.current = true;
    setBusy(true);
    setSubmitted(true);
    setError('');
    try {
      sessionStorage.setItem(storageKey + ':pending', JSON.stringify({ quiz, answers }));
      await learningApi.submit(
        id,
        lessonId,
        key.current,
        quiz.questions.map((q) => ({ questionId: q.id, selectedOptionIndex: answers[q.id] })),
      );
      sessionStorage.removeItem(storageKey);
      sessionStorage.removeItem(storageKey + ':pending');
      navigate(lessonId ? `/learning/${id}/lessons/${lessonId}` : `/learning/${id}`, { replace: true });
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  return (
    <>
      <Link to={lessonId ? `/learning/${id}/lessons/${lessonId}` : `/learning/${id}`}>← Назад</Link>
      {error && (
        <p className="notice error" role="alert">
          {error}
        </p>
      )}
      {!quiz && !error && <p role="status">Загрузка…</p>}
      {quiz && (
        <form onSubmit={submit} className="form">
          <h1>{quiz.title}</h1>
          <p>
            Ответов {Object.keys(answers).length}/{quiz.questions.length} · Осталось попыток:{' '}
            {quiz.attemptsRemaining}
          </p>
          {quiz.questions.map((q, i) => (
            <fieldset className="panel" key={q.id} disabled={busy || submitted}>
              <legend>
                {i + 1}. {q.text}
              </legend>
              {q.options.map((o, index) => (
                <label className="quiz-option" key={index}>
                  <input
                    required
                    type="radio"
                    name={q.id}
                    checked={answers[q.id] === index}
                    onChange={() => setAnswers((a) => ({ ...a, [q.id]: index }))}
                  />
                  {o}
                </label>
              ))}
            </fieldset>
          ))}
          <button
            className="button button-primary"
            disabled={busy || Object.keys(answers).length !== quiz.questions.length}
          >
            {busy ? 'Сохраняем…' : 'Отправить ответы'}
          </button>
        </form>
      )}
    </>
  );
}

export function AssignProgram() {
  const [params] = useSearchParams();
  const programId = params.get('programId') ?? '';
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [selected, setSelected] = useState<string[]>([]);
  const [error, setError] = useState('');
  const [success, setSuccess] = useState(false);
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  useEffect(() => {
    let active = true;
    (async () => {
      const all: Employee[] = [];
      let offset: number | null = 0;
      while (offset !== null) {
        const p = await api.employees(offset);
        all.push(...p.items.filter((e) => e.isActive));
        offset = p.nextOffset;
      }
      if (active) setEmployees(all);
    })().catch((e) => {
      if (active) setError(problemMessage(e));
    });
    return () => {
      active = false;
    };
  }, []);
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError('');
    try {
      await learningApi.assign(programId, selected);
      setSuccess(true);
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }
  return (
    <>
      <Link to={`/programs/${programId}`}>← К программе</Link>
      <h1>Назначить сотрудникам</h1>
      {error && (
        <p className="notice error" role="alert">
          {error}
        </p>
      )}
      {success ? (
        <section className="panel">
          <p role="status">Программа назначена выбранным сотрудникам.</p>
          <Link to="/assignments">Перейти к назначениям</Link>
        </section>
      ) : (
        <form className="panel form" onSubmit={submit}>
          {employees.length === 0 && <p>Нет доступных сотрудников.</p>}
          {employees.map((e) => (
            <label className="quiz-option" key={e.id}>
              <input
                disabled={busy}
                type="checkbox"
                checked={selected.includes(e.id)}
                onChange={(event) =>
                  setSelected((ids) =>
                    event.target.checked ? [...ids, e.id] : ids.filter((id) => id !== e.id),
                  )
                }
              />
              {e.firstName} {e.lastName} ({e.email})
            </label>
          ))}
          <button
            className="button button-primary"
            disabled={busy || selected.length === 0 || !programId || selected.length > 100}
          >
            {busy ? 'Назначаем…' : 'Подтвердить назначение'}
          </button>
        </form>
      )}
    </>
  );
}
