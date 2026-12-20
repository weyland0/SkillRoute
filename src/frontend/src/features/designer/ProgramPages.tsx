import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { problemMessage } from '../../shared/api';
import { documentsApi, type KnowledgeDocument } from '../knowledge/documentsApi';
import { programsApi, type GenerationSettings, type ProgramSummary, type Status } from './programsApi';

export const date = new Intl.DateTimeFormat('ru', { dateStyle: 'medium' });

export function ProgramBadge({ status }: { status: Status }) {
  return <span className={'status ' + (status === 'published' ? 'active' : 'inactive')}>
    {status === 'published' ? 'Опубликована' : 'Черновик'}
  </span>;
}

export function ProgramList() {
  const [filter, setFilter] = useState<Status | ''>('');
  const [items, setItems] = useState<ProgramSummary[] | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [reload, setReload] = useState(0);
  const nextRequest = useRef<AbortController | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    programsApi.list(filter, null, controller.signal).then(result => {
      if (!controller.signal.aborted) { setItems(result.items); setCursor(result.nextCursor); }
    }).catch((failure: unknown) => {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    });
    return () => { controller.abort(); nextRequest.current?.abort(); nextRequest.current = null; };
  }, [filter, reload]);

  function reset() { setBusy(false); setItems(null); setCursor(null); setError(''); }

  async function more() {
    if (!cursor || nextRequest.current) return;
    const controller = new AbortController();
    nextRequest.current = controller;
    setBusy(true);
    setError('');
    try {
      const page = await programsApi.list(filter, cursor, controller.signal);
      if (!controller.signal.aborted) { setItems(previous => [...(previous ?? []), ...page.items]); setCursor(page.nextCursor); }
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      if (!controller.signal.aborted) { nextRequest.current = null; setBusy(false); }
    }
  }

  return <>
    <div className="page-intro"><h1>Учебные программы</h1></div>
    <section className="panel" aria-label="Список программ">
      <div className="panel-heading">
        <label>Статус<select value={filter} onChange={(event) => {
          reset();
          setFilter(event.currentTarget.value as Status | '');
        }}><option value="">Все программы</option><option value="draft">Черновики</option>
          <option value="published">Опубликованные</option></select></label>
        <Link className="button button-primary" to="/programs/new">Создать программу</Link>
      </div>
      {error && <p className="notice error" role="alert">{error}
        <button className="text-button" type="button" onClick={() => { reset(); setReload(value => value + 1); }}>Обновить</button>
      </p>}
      {!items && !error && <p className="empty" role="status">Загружаем программы…</p>}
      {items?.length === 0 && <p className="empty">{filter
        ? 'Программ с таким статусом пока нет.'
        : 'Программ пока нет. Создайте первую на основе документов базы знаний.'}</p>}
      {!!items?.length && <ul className="designer-list">{items.map(program => <li key={program.id}>
        <div><Link className="document-link" to={'/programs/' + program.id}>{program.title}</Link>
          <p className="muted">{program.description}</p></div>
        <div className="program-meta"><ProgramBadge status={program.status} />
          <span className="muted">Уроков: {program.lessonCount} · {date.format(new Date(program.createdAtUtc))}</span></div>
      </li>)}</ul>}
      {cursor && <button className="button button-outline more" type="button" disabled={busy}
        onClick={() => void more()}>{busy ? 'Загружаем…' : 'Загрузить ещё'}</button>}
    </section>
  </>;
}

export function NewProgram() {
  const navigate = useNavigate();
  const [settings, setSettings] = useState<GenerationSettings | null>(null);
  const [documents, setDocuments] = useState<KnowledgeDocument[] | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [selected, setSelected] = useState<string[]>([]);
  const [error, setError] = useState('');
  const [loadingMore, setLoadingMore] = useState(false);
  const [busy, setBusy] = useState(false);
  const pending = useRef<AbortController | null>(null);
  const pagination = useRef<AbortController | null>(null);
  const retryKey = useRef<{ payload: string; key: string } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([programsApi.settings(controller.signal), documentsApi.list(controller.signal)])
      .then(([settings, documents]) => {
        if (controller.signal.aborted) return;
        setSettings(settings); setDocuments(documents.items); setCursor(documents.nextCursor);
      }).catch((failure: unknown) => {
        if (!controller.signal.aborted) setError(problemMessage(failure));
      });
    return () => { controller.abort(); pending.current?.abort(); pagination.current?.abort(); };
  }, []);

  async function moreDocuments() {
    if (!cursor || pagination.current) return;
    const controller = new AbortController();
    pagination.current = controller;
    setLoadingMore(true);
    setError('');
    try {
      const result = await documentsApi.list(controller.signal, cursor);
      if (!controller.signal.aborted) {
        setDocuments(previous => [...(previous ?? []), ...result.items]);
        setCursor(result.nextCursor);
      }
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      pagination.current = null;
      if (!controller.signal.aborted) setLoadingMore(false);
    }
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings?.available || selected.length === 0 || pending.current) return;
    const form = new FormData(event.currentTarget);
    const input = {
      title: String(form.get('title') ?? '').trim(),
      learningGoal: String(form.get('learningGoal') ?? '').trim(),
      instructions: String(form.get('instructions') ?? '').trim(),
      sourceDocumentIds: selected,
    };
    if (!input.title) { setError('Укажите название программы.'); return; }
    const payload = JSON.stringify(input);
    if (retryKey.current?.payload !== payload) retryKey.current = { payload, key: crypto.randomUUID() };
    const controller = new AbortController();
    pending.current = controller;
    setError('');
    setBusy(true);
    try {
      const program = await programsApi.generate(input, retryKey.current.key, controller.signal);
      if (!controller.signal.aborted) navigate('/programs/' + program.id, { replace: true });
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      pending.current = null;
      if (!controller.signal.aborted) setBusy(false);
    }
  }

  return <>
    <Link to="/programs" className="back">← К программам</Link>
    <section className="panel designer-editor">
      <h1>Создать программу</h1>
      {settings?.provider === 'fake' && <p className="notice">Демонстрационная генерация. Документы остаются на сервере SkillRoute.</p>}
      {settings?.available === false && <p className="notice error" role="status">GroqCloud не настроен или не разрешён для вашей организации.</p>}
      {error && <p className="notice error" role="alert">{error}</p>}
      {!documents && !error && <p role="status">Загружаем источники…</p>}
      {documents?.length === 0 && <p className="empty">Готовых документов пока нет. <Link to="/documents">Загрузить документ в базу знаний</Link></p>}
      {!!documents?.length && <form className="form" onSubmit={submit}>
        <label>Название программы<input name="title" required maxLength={160} disabled={busy} /></label>
        <label>Цель обучения<textarea name="learningGoal" rows={2} maxLength={400} disabled={busy} /></label>
        <label>Пожелания<textarea name="instructions" rows={2} maxLength={600} disabled={busy} /></label>
        <fieldset className="designer-fieldset" disabled={busy}>
          <legend>Документы</legend>
          <p className="muted">Выбрано {selected.length} из {settings?.maxDocuments ?? 3}. Порядок выбора задаёт порядок источников.</p>
          {documents.map(document => <label className="designer-check" key={document.id}>
            <input type="checkbox" checked={selected.includes(document.id)}
              disabled={!selected.includes(document.id) && selected.length >= (settings?.maxDocuments ?? 3)}
              onChange={(event) => {
                const checked = event.currentTarget.checked;
                setSelected(previous => checked ? [...previous, document.id] : previous.filter(id => id !== document.id));
              }} />
            <span>{document.fileName}</span>
          </label>)}
          {cursor && <button className="button button-outline" type="button" disabled={loadingMore}
            onClick={() => void moreDocuments()}>Показать ещё документы</button>}
        </fieldset>
        <div className="actions">
          <button type="submit" className="button button-primary"
            disabled={busy || !settings?.available || selected.length === 0}>{busy ? 'Формируем программу…' : 'Сгенерировать программу'}</button>
          {busy && <button type="button" className="button button-outline" onClick={() => {
            pending.current?.abort();
            setBusy(false);
            setError('Запрос отменён. Если черновик уже сохранился, повтор откроет его.');
          }}>Отменить запрос</button>}
        </div>
        {busy && <p className="muted" role="status">Обычно генерация занимает до минуты.</p>}
      </form>}
    </section>
  </>;
}
