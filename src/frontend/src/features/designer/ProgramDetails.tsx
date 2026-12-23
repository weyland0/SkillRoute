import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { problemMessage } from '../../shared/api';
import { ProgramBadge, date } from './ProgramPages';
import { programsApi, type DraftContent, type Program, type QuestionInput } from './programsApi';

type EditedQuestion = QuestionInput & { key: string };
type EditedLesson = { id?: string; key: string; title: string; content: string; questions: EditedQuestion[] };
type EditedProgram = { title: string; description: string; objectives: string; lessons: EditedLesson[] };

function fromProgram(program: Program): EditedProgram {
  return {
    title: program.title, description: program.description, objectives: program.learningObjectives.join('\n'),
    lessons: program.lessons.map(lesson => ({
      id: lesson.id, key: lesson.id, title: lesson.title, content: lesson.content,
      questions: lesson.questions.map(question => ({ ...question, key: question.id })),
    })),
  };
}

function toDraft(editor: EditedProgram): DraftContent {
  return {
    title: editor.title, description: editor.description,
    learningObjectives: editor.objectives.split('\n').map(line => line.trim()).filter(Boolean),
    lessons: editor.lessons.map(lesson => ({
      id: lesson.id, title: lesson.title, content: lesson.content, questions: lesson.questions.map(question => ({
        id: question.id, text: question.text, options: question.options, correctOptionIndex: question.correctOptionIndex,
        explanation: question.explanation,
      })),
    })),
  };
}

function newQuestion(): EditedQuestion {
  return { key: crypto.randomUUID(), text: '', options: ['', ''], correctOptionIndex: 0, explanation: '' };
}

function move<T>(items: T[], index: number, offset: number) {
  const copy = items.slice();
  [copy[index], copy[index + offset]] = [copy[index + offset], copy[index]];
  return copy;
}

export function ProgramDetails() {
  const { id } = useParams();
  const navigate = useNavigate();
  const [program, setProgram] = useState<Program | null>(null);
  const [editor, setEditor] = useState<EditedProgram | null>(null);
  const [dirty, setDirty] = useState(false);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState<'save' | 'publish' | 'delete' | null>(null);
  const [confirm, setConfirm] = useState<'publish' | 'delete' | null>(null);
  const [success, setSuccess] = useState('');
  const [reload, setReload] = useState(0);
  const action = useRef<AbortController | null>(null);

  function apply(result: Program) {
    setProgram(result);
    setEditor(fromProgram(result));
    setDirty(false);
  }

  useEffect(() => {
    if (!id) return;
    const controller = new AbortController();
    programsApi.get(id, controller.signal).then(result => {
      if (!controller.signal.aborted) { apply(result); setError(''); }
    }).catch((failure: unknown) => {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    }).finally(() => {
      if (!controller.signal.aborted) setLoading(false);
    });
    return () => { controller.abort(); action.current?.abort(); action.current = null; };
  }, [id, reload]);

  function change(update: (value: EditedProgram) => EditedProgram) {
    setEditor(current => current && update(current));
    setDirty(true);
    setSuccess('');
    setConfirm(null);
  }

  async function submit(method: 'save' | 'publish' | 'delete') {
    if (!program || !editor || action.current) return;
    const controller = new AbortController();
    action.current = controller;
    setBusy(method);
    setError('');
    setSuccess('');
    try {
      if (method === 'delete') {
        await programsApi.remove(program.id, program.revision, controller.signal);
        if (!controller.signal.aborted) navigate('/programs', { replace: true });
        return;
      }
      const saved = method === 'save'
        ? await programsApi.update(program.id, toDraft(editor), program.revision, controller.signal)
        : await programsApi.publish(program.id, program.revision, controller.signal);
      if (controller.signal.aborted) return;
      apply(saved);
      setConfirm(null);
      setSuccess(method === 'save' ? 'Черновик сохранён.' : 'Программа опубликована.');
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      if (!controller.signal.aborted) { action.current = null; setBusy(null); }
    }
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void submit('save');
  }

  function refresh() {
    if (dirty && !window.confirm('Несохранённые изменения пропадут. Обновить программу?')) return;
    setLoading(true);
    setError('');
    setSuccess('');
    setProgram(null);
    setConfirm(null);
    setReload(value => value + 1);
  }

  return <>
    <Link className="back" to="/programs">← К программам</Link>
    {loading && <p role="status">Загружаем программу…</p>}
    {error && <div className="notice error" role="alert">{error}
      <button type="button" className="text-button" onClick={refresh} disabled={!!busy}>Обновить</button>
    </div>}
    {success && <p className="notice success" role="status">{success}</p>}
    {program?.id === id && program && editor && !loading && <>
      <div className="page-intro document-intro">
        <h1>{program.title}</h1>
        <div className="program-meta"><ProgramBadge status={program.status} />
          {program.generationModel === 'fake' && <span className="muted">Демонстрационная генерация</span>}
          {program.publishedAtUtc && <span className="muted">Дата публикации {date.format(new Date(program.publishedAtUtc))}</span>}
        </div>
      </div>
      <section className="panel program-section"><h2>Источники</h2>
        <ul className="program-sources">{program.sources.map(source =>
          <li key={source.documentId}><Link to={'/documents/' + source.documentId}>{source.fileName}</Link></li>)}</ul>
      </section>
      {program.status === 'published' ? <><Link className="button button-primary" to={"/assignments/new?programId=" + program.id}>Назначить сотрудникам</Link><Link className="button button-outline" to={"/simulator/scenarios/new?programId=" + program.id}>Создать сценарий переговоров</Link><Published program={program} /></> :
        <form className="form" onSubmit={save}>
          <fieldset className="panel designer-fieldset" disabled={!!busy}>
            <legend>Общие сведения</legend>
            <div className="form">
              <label>Название программы<input required maxLength={160} value={editor.title}
                onChange={event => change(value => ({ ...value, title: event.target.value }))} /></label>
              <label>Описание<textarea required minLength={12} maxLength={1500} rows={3} value={editor.description}
                onChange={event => change(value => ({ ...value, description: event.target.value }))} /></label>
              <label>Цели обучения<textarea required rows={3} value={editor.objectives}
                onChange={event => change(value => ({ ...value, objectives: event.target.value }))} />
                <span className="hint">Одна цель на строку, до шести целей.</span></label>
            </div>
          </fieldset>
          {editor.lessons.map((lesson, index) => <LessonEditor key={lesson.key} lesson={lesson} index={index}
            total={editor.lessons.length} busy={!!busy}
            update={update => change(value => ({
              ...value, lessons: value.lessons.map((row, position) => position === index ? update(row) : row),
            }))}
            onMove={offset => change(value => ({ ...value, lessons: move(value.lessons, index, offset) }))}
            onRemove={() => change(value => ({ ...value, lessons: value.lessons.filter(row => row.key !== lesson.key) }))} />)}
          <div className="actions program-edit-actions">
            <button type="button" className="button button-outline" disabled={!!busy || editor.lessons.length >= 4}
              onClick={() => change(value => ({ ...value, lessons: [...value.lessons, {
                key: crypto.randomUUID(), title: '', content: '', questions: [newQuestion()],
              }] }))}>Добавить урок</button>
            <button type="submit" className="button button-primary" disabled={!!busy || !dirty}>
              {busy === 'save' ? 'Сохраняем…' : 'Сохранить черновик'}
            </button>
            <button type="button" className="button button-outline" disabled={!!busy || dirty}
              onClick={() => setConfirm('publish')}>Опубликовать программу</button>
            <button type="button" className="button button-danger" disabled={!!busy}
              onClick={() => setConfirm('delete')}>Удалить черновик</button>
          </div>
          {dirty && <p className="hint" role="status">Перед публикацией сохраните правки.</p>}
          {confirm && <section className="panel" aria-labelledby="program-confirmation">
            <h2 id="program-confirmation">{confirm === 'publish' ? 'Опубликовать программу?' : 'Удалить черновик?'}</h2>
            <p className="muted">{confirm === 'publish'
              ? 'Подтвердите, что проверили уроки и правильные ответы. После публикации материалы доступны только для просмотра.'
              : 'Учебные материалы черновика будут удалены. Исходные документы сохранятся.'}</p>
            <div className="actions">
              <button type="button" className={confirm === 'publish' ? 'button button-primary' : 'button button-danger'}
                disabled={!!busy} onClick={() => void submit(confirm)}>
                {confirm === 'publish' ? 'Подтвердить публикацию' : 'Подтвердить удаление'}
              </button>
              <button type="button" className="button button-outline" disabled={!!busy} onClick={() => setConfirm(null)}>Отмена</button>
            </div>
          </section>}
        </form>}
    </>}
  </>;
}

function LessonEditor({ lesson, index, total, busy, update, onMove, onRemove }: {
  lesson: EditedLesson; index: number; total: number; busy: boolean;
  update: (change: (lesson: EditedLesson) => EditedLesson) => void; onMove: (offset: number) => void; onRemove: () => void;
}) {
  return <fieldset className="panel designer-fieldset" disabled={busy}>
    <legend>Урок {index + 1}</legend>
    <div className="actions program-section">
      <button className="button button-outline" type="button" disabled={index === 0} onClick={() => onMove(-1)}>Выше</button>
      <button className="button button-outline" type="button" disabled={index === total - 1} onClick={() => onMove(1)}>Ниже</button>
      <button className="button button-danger" type="button" disabled={total < 2} onClick={onRemove}>Удалить урок</button>
    </div>
    <div className="form">
      <label>Название урока<input required maxLength={160} value={lesson.title}
        onChange={event => update(row => ({ ...row, title: event.target.value }))} /></label>
      <label>Содержание урока<textarea rows={6} required minLength={25} maxLength={4000} value={lesson.content}
        onChange={event => update(row => ({ ...row, content: event.target.value }))} /></label>
      {lesson.questions.map((question, questionIndex) => <QuestionEditor key={question.key} question={question}
        index={questionIndex} total={lesson.questions.length}
        update={edit => update(row => ({
          ...row, questions: row.questions.map(item => item.key === question.key ? edit(item) : item),
        }))}
        onMove={offset => update(row => ({ ...row, questions: move(row.questions, questionIndex, offset) }))}
        onRemove={() => update(row => ({ ...row, questions: row.questions.filter(item => item.key !== question.key) }))} />)}
      <div><button className="button button-outline" type="button" disabled={lesson.questions.length >= 3}
        onClick={() => update(row => ({ ...row, questions: [...row.questions, newQuestion()] }))}>Добавить вопрос</button></div>
    </div>
  </fieldset>;
}

function QuestionEditor({ question, index, total, update, onMove, onRemove }: {
  question: EditedQuestion; index: number; total: number; update: (change: (question: EditedQuestion) => EditedQuestion) => void;
  onMove: (offset: number) => void; onRemove: () => void;
}) {
  return <fieldset className="designer-fieldset question">
    <legend>Вопрос {index + 1}</legend>
    <div className="form">
      <label>Текст вопроса<textarea rows={2} required minLength={5} maxLength={700} value={question.text}
        onChange={event => update(row => ({ ...row, text: event.target.value }))} /></label>
      <p className="hint">Отметьте один правильный ответ.</p>
      {question.options.map((option, position) => <div key={position} className={
        'answer-option' + (question.correctOptionIndex === position ? ' correct-answer' : '')
      }>
        <input type="radio" name={'correct-' + question.key} checked={question.correctOptionIndex === position}
          aria-label={'Вариант ' + (position + 1) + ' правильный'} onChange={() => update(row => ({ ...row, correctOptionIndex: position }))} />
        <label>Вариант {position + 1}<input required maxLength={400} value={option} onChange={(event) => {
          const text = event.currentTarget.value;
          update(row => ({ ...row, options: row.options.map((value, i) => i === position ? text : value) }));
        }} /></label>
        <button type="button" className="button button-outline" disabled={question.options.length <= 2}
          aria-label={'Удалить вариант ' + (position + 1)} onClick={() => update(row => ({
            ...row,
            options: row.options.filter((_, i) => i !== position),
            correctOptionIndex: row.correctOptionIndex === position ? 0
              : row.correctOptionIndex > position ? row.correctOptionIndex - 1 : row.correctOptionIndex,
          }))}>Убрать</button>
      </div>)}
      <div><button type="button" className="button button-outline" disabled={question.options.length >= 5}
        onClick={() => update(row => ({ ...row, options: [...row.options, ''] }))}>Добавить вариант</button></div>
      <label>Объяснение ответа<textarea rows={2} required minLength={8} maxLength={1000} value={question.explanation}
        onChange={event => update(row => ({ ...row, explanation: event.target.value }))} /></label>
      <div className="actions">
        <button type="button" className="button button-outline" disabled={index === 0} onClick={() => onMove(-1)}>Вопрос выше</button>
        <button type="button" className="button button-outline" disabled={index === total - 1} onClick={() => onMove(1)}>Вопрос ниже</button>
        <button type="button" className="button button-danger" disabled={total < 2} onClick={onRemove}>Удалить вопрос</button>
      </div>
    </div>
  </fieldset>;
}

function Published({ program }: { program: Program }) {
  return <div className="program-read">
    <section className="panel">
      <h2>О программе</h2><p>{program.description}</p>
      <h3>Цели обучения</h3><ul>{program.learningObjectives.map((objective, index) => <li key={index}>{objective}</li>)}</ul>
    </section>
    {program.lessons.map(lesson => <section className="panel" key={lesson.id}>
      <h2>{lesson.sortOrder}. {lesson.title}</h2>
      <p className="lesson-content">{lesson.content}</p>
      <h3>Тест к уроку</h3>
      {lesson.questions.map(question => <div className="published-question" key={question.id}>
        <h4>{question.sortOrder}. {question.text}</h4>
        <ol>{question.options.map((option, index) =>
          <li key={index} className={index === question.correctOptionIndex ? 'marked-answer' : undefined}>
            {option}{index === question.correctOptionIndex && <span className="hint"> · правильный ответ</span>}
          </li>)}</ol>
        <p>{question.explanation}</p>
      </div>)}
    </section>)}
  </div>;
}
