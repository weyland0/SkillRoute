import { useCallback, useEffect, useRef } from "react";
import { useBlocker, useLocation } from "react-router-dom";
import { useSession } from "../app/Session";

// The data router also catches Back/Forward, including links outside the editor.
export function useUnsavedChanges(active: boolean) {
  const { user } = useSession();
  const location = useLocation();
  active = active && !!user;
  const allowed = useRef(false);
  useEffect(() => {
    allowed.current = false;
  }, [location.key]);
  const blocker = useBlocker(
    useCallback(() => active && !allowed.current, [active]),
  );
  useEffect(() => {
    if (blocker.state !== "blocked") return;
    if (
      window.confirm(
        "Есть несохранённые данные или незавершённый запрос. Покинуть страницу?",
      )
    )
      blocker.proceed();
    else blocker.reset();
  }, [blocker]);
  useEffect(() => {
    if (!active) return;
    const beforeUnload = (event: BeforeUnloadEvent) => {
      if (!allowed.current) {
        event.preventDefault();
        event.returnValue = "";
      }
    };
    const logout = (event: Event) => {
      if (!window.confirm("Есть несохранённые данные. Выйти из аккаунта?"))
        event.preventDefault();
    };
    window.addEventListener("beforeunload", beforeUnload);
    window.addEventListener("skillroute-before-logout", logout);
    return () => {
      window.removeEventListener("beforeunload", beforeUnload);
      window.removeEventListener("skillroute-before-logout", logout);
    };
  }, [active]);
  // Only for navigation after a successful operation, never for user clicks.
  return () => {
    allowed.current = true;
  };
}
