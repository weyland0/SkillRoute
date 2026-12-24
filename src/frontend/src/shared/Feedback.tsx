import { useEffect, useId, useRef, type ReactNode } from "react";

export function LoadingState({
  children = "Загружаем данные…",
}: {
  children?: ReactNode;
}) {
  return (
    <p className="empty loading-state" role="status">
      <span className="loading-dot" aria-hidden="true" />
      {children}
    </p>
  );
}
export function ErrorState({
  error,
  retry,
}: {
  error: string;
  retry?: () => void;
}) {
  return (
    <div className="notice error" role="alert">
      {error}
      {retry && (
        <button className="button button-outline" onClick={retry}>
          Повторить загрузку
        </button>
      )}
    </div>
  );
}
export function ConfirmationDialog({
  title,
  children,
  confirm,
  cancel,
  busy = false,
  action = "Подтвердить",
}: {
  title: string;
  children: ReactNode;
  confirm: () => void;
  cancel: () => void;
  busy?: boolean;
  action?: string;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  useEffect(() => {
    const dialog = ref.current!;
    const previous = document.activeElement as HTMLElement | null;
    dialog.showModal();
    return () => {
      dialog.close();
      previous?.focus();
    };
  }, []);
  return (
    <dialog
      ref={ref}
      className="confirmation-dialog"
      aria-labelledby={titleId}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) cancel();
      }}
    >
      <h2 id={titleId}>{title}</h2>
      <div className="dialog-description">{children}</div>
      <div className="actions">
        <button
          autoFocus
          className="button button-outline"
          disabled={busy}
          onClick={cancel}
        >
          Отмена
        </button>
        <button
          className="button button-danger"
          disabled={busy}
          onClick={confirm}
        >
          {busy ? "Выполняем…" : action}
        </button>
      </div>
    </dialog>
  );
}
