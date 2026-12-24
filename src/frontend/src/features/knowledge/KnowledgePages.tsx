import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { useUnsavedChanges } from '../../shared/useUnsavedChanges';
import { ApiError, problemMessage } from '../../shared/api';
import { documentsApi, type DocumentPreview, type KnowledgeDocument } from './documentsApi';

const date = new Intl.DateTimeFormat('ru', { dateStyle: 'medium', timeStyle: 'short' });

function size(bytes: number) {
  if (bytes < 1024) return bytes + ' Б';
  const scaled = bytes < 1024 * 1024 ? bytes / 1024 : bytes / (1024 * 1024);
  return new Intl.NumberFormat('ru', { maximumFractionDigits: 1 }).format(scaled) +
    (bytes < 1024 * 1024 ? ' КиБ' : ' МиБ');
}

export function KnowledgeBase() {
  const [documents, setDocuments] = useState<KnowledgeDocument[] | null>(null);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [error, setError] = useState('');
  const [loadVersion, setLoadVersion] = useState(0);
  const [loadingMore, setLoadingMore] = useState(false);
  const pagination = useRef<AbortController | null>(null);
  const navigate = useNavigate();
  const location = useLocation();

  useEffect(() => {
    const controller = new AbortController();
    documentsApi.list(controller.signal).then((page) => {
      if (controller.signal.aborted) return;
      setDocuments(page.items);
      setNextCursor(page.nextCursor);
    }).catch((failure: unknown) => {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    });
    return () => {
      controller.abort();
      pagination.current?.abort();
    };
  }, [loadVersion]);

  async function loadMore() {
    if (!nextCursor || pagination.current) return;
    const controller = new AbortController();
    pagination.current = controller;
    setError('');
    setLoadingMore(true);
    try {
      const page = await documentsApi.list(controller.signal, nextCursor);
      if (controller.signal.aborted) return;
      setDocuments((current) => [...(current ?? []), ...page.items]);
      setNextCursor(page.nextCursor);
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      pagination.current = null;
      if (!controller.signal.aborted) setLoadingMore(false);
    }
  }

  return (
    <>
      <div className="page-intro"><h1>База знаний</h1><p>Корпоративные документы вашей организации.</p></div>
      {(location.state as { deleted?: boolean } | null)?.deleted &&
        <p className="notice success" role="status">Документ удалён.</p>}
      <div className="knowledge-grid">
        <section className="panel" aria-labelledby="documents-heading">
          <div className="panel-heading"><h2 id="documents-heading">Документы</h2></div>
          {error && <div className="notice error" role="alert">{error}
            <button type="button" className="text-button" onClick={() => {
              setDocuments(null); setLoadingMore(false); setError(''); setLoadVersion((value) => value + 1);
            }}>Обновить список</button>
          </div>}
          {!documents && !error && <p className="empty" role="status">Загружаем документы…</p>}
          {documents?.length === 0 && <p className="empty">Документов пока нет. Загрузите первый PDF или DOCX.</p>}
          {!!documents?.length &&
            <div className="table-scroll"><table>
              <thead><tr><th scope="col">Название</th><th scope="col">Размер</th><th scope="col">Загружен</th></tr></thead>
              <tbody>{documents.map((document) => <tr key={document.id}>
                <td><Link className="document-link" to={'/documents/' + document.id}>{document.fileName}</Link></td>
                <td>{size(document.sizeBytes)}</td>
                <td>{date.format(new Date(document.createdAt))}</td>
              </tr>)}</tbody>
            </table></div>}
          {nextCursor && <button className="button button-outline more" type="button" disabled={loadingMore}
            onClick={() => void loadMore()}>{loadingMore ? 'Загружаем…' : 'Загрузить ещё'}</button>}
        </section>
        <UploadPanel onUploaded={(document) => navigate('/documents/' + document.id, { state: { uploaded: true } })} />
      </div>
    </>
  );
}

function UploadPanel({ onUploaded }: { onUploaded: (document: KnowledgeDocument) => void }) {
  const [selection, setSelection] = useState<{ file: File; key: string } | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = useRef<AbortController | null>(null);
  const allowNavigation = useUnsavedChanges(!!selection || busy);
  useEffect(() => () => pending.current?.abort(), []);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selection || pending.current) return;
    setError('');
    setBusy(true);
    const controller = new AbortController();
    pending.current = controller;
    try {
      const document = await documentsApi.upload(selection.file, selection.key, controller.signal);
      if (!controller.signal.aborted) { allowNavigation(); onUploaded(document); }
    } catch (failure) {
      if (!controller.signal.aborted) setError(problemMessage(failure));
    } finally {
      pending.current = null;
      if (!controller.signal.aborted) setBusy(false);
    }
  }

  return (
    <section className="panel knowledge-upload" aria-labelledby="upload-heading">
      <h2 id="upload-heading">Загрузить документ</h2>
      <p className="muted">PDF с текстовым слоем или DOCX, до 10 МиБ.</p>
      {error && <p className="notice error" role="alert">{error}</p>}
      <form className="form" onSubmit={submit}>
        <label className="file-picker">
          <input type="file" name="file" aria-label="Выбрать файл" accept=".pdf,.docx" disabled={busy} onChange={(event) => {
            setError('');
            const file = event.currentTarget.files?.[0];
            if (file && (!/\.(pdf|docx)$/i.test(file.name) || file.size === 0 || file.size > 10 * 1024 * 1024)) {
              setError(file.size === 0 ? 'Выбранный файл пуст.' : file.size > 10 * 1024 * 1024 ? 'Файл превышает 10 МиБ.' : 'Выберите PDF или DOCX.'); setSelection(null); event.currentTarget.value = ''; return;
            }
            setSelection(file ? { file, key: crypto.randomUUID() } : null);
          }} />
          <span className="button button-outline" aria-hidden="true">Выбрать файл</span>
          <span className="hint" aria-live="polite">{selection?.file.name ?? 'Файл не выбран'}</span>
        </label>
        <button className="button button-primary" disabled={busy || !selection}>{busy ? 'Извлекаем текст…' : 'Загрузить'}</button>
      </form>
    </section>
  );
}

export function DocumentDetails() {
  const { id } = useParams();
  const navigate = useNavigate();
  const location = useLocation();
  const [detail, setDetail] = useState<{ document: KnowledgeDocument; preview: DocumentPreview } | null>(null);
  const [loadError, setLoadError] = useState('');
  const [actionError, setActionError] = useState('');
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState<'download' | 'delete' | null>(null);
  const action = useRef<AbortController | null>(null);
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    if (!id) return;
    setDetail(null); setLoadError(''); setActionError(''); setConfirm(false); setBusy(null); action.current = null;
    const controller = new AbortController();
    Promise.all([documentsApi.get(id, controller.signal), documentsApi.preview(id, controller.signal)])
      .then(([document, preview]) => {
        if (!controller.signal.aborted) { setLoadError(''); setDetail({ document, preview }); }
      }).catch((failure: unknown) => {
        if (!controller.signal.aborted) setLoadError(problemMessage(failure));
      });
    return () => {
      controller.abort();
      action.current?.abort();
    };
  }, [id, revision]);

  async function download(document: KnowledgeDocument) {
    if (action.current) return;
    const controller = new AbortController();
    action.current = controller;
    setBusy('download');
    setActionError('');
    try {
      const original = await documentsApi.download(document.id, controller.signal);
      const url = URL.createObjectURL(original);
      const link = window.document.createElement('a');
      link.href = url;
      link.download = document.fileName;
      link.click();
      window.setTimeout(() => URL.revokeObjectURL(url), 1_000);
    } catch (failure) {
      if (!controller.signal.aborted) setActionError(problemMessage(failure));
    } finally {
      if (!controller.signal.aborted) { action.current = null; setBusy(null); }
    }
  }

  async function remove(document: KnowledgeDocument) {
    if (action.current) return;
    const controller = new AbortController();
    action.current = controller;
    setBusy('delete');
    setActionError('');
    try {
      await documentsApi.delete(document.id, controller.signal);
      navigate('/documents', { replace: true, state: { deleted: true } });
    } catch (failure) {
      if (controller.signal.aborted) return;
      if (failure instanceof ApiError && failure.code === 'not_found') {
        navigate('/documents', { replace: true });
        return;
      }
      setActionError(problemMessage(failure));
    } finally {
      if (!controller.signal.aborted) { action.current = null; setBusy(null); }
    }
  }

  return (
    <>
      <Link to="/documents" className="back">← К документам</Link>
      {loadError && <div className="notice error" role="alert">{loadError}<button className="text-button" onClick={() => setRevision(x => x + 1)}>Повторить загрузку</button></div>}
      {(!detail || detail.document.id !== id) && !loadError && <p role="status">Загружаем документ…</p>}
      {detail?.document.id === id && detail && !loadError && (
        <>
          <div className="page-intro document-intro">
            <h1>{detail.document.fileName}</h1>
            <p>{detail.document.fileExtension.slice(1).toUpperCase()} · {size(detail.document.sizeBytes)} · {date.format(new Date(detail.document.createdAt))}</p>
          </div>
          {(location.state as { uploaded?: boolean } | null)?.uploaded &&
            <p className="notice success" role="status">Документ загружен, текст извлечён.</p>}
          {actionError && <p className="notice error" role="alert">{actionError}</p>}
          <div className="actions document-actions">
            <Link className="button button-outline" to="/simulator/scenarios/new">Создать сценарий с документами</Link>
            <button type="button" className="button button-primary" disabled={!!busy}
              onClick={() => void download(detail.document)}>{busy === 'download' ? 'Скачиваем…' : 'Скачать оригинал'}</button>
            <button type="button" className="button button-danger" disabled={!!busy || confirm} onClick={() => setConfirm(true)}>
              Удалить документ
            </button>
          </div>
          {confirm && <section className="panel delete-confirmation" aria-labelledby="delete-heading">
            <h2 id="delete-heading">Удалить этот документ?</h2>
            <p>Оригинал и извлечённый текст будут удалены из базы знаний.</p>
            <div className="actions">
              <button type="button" className="button button-danger" disabled={!!busy} onClick={() => void remove(detail.document)}>
                {busy === 'delete' ? 'Удаляем…' : 'Подтвердить удаление'}
              </button>
              <button type="button" className="button button-outline" disabled={!!busy} onClick={() => setConfirm(false)}>Отмена</button>
            </div>
          </section>}
          <section className="panel" aria-labelledby="preview-heading">
            <div className="panel-heading"><h2 id="preview-heading">Извлечённый текст</h2></div>
            <p className="muted">{new Intl.NumberFormat('ru').format(detail.preview.characterCount)} символов
              {detail.preview.truncated ? ' · показан начальный фрагмент' : ''}</p>
            <pre className="document-preview">{detail.preview.text}</pre>
          </section>
        </>
      )}
    </>
  );
}
