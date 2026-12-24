import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';
import { api, ApiError, problemMessage, type Profile } from '../shared/api';

type Session = {
  user: Profile | null;
  loading: boolean;
  initialError: string;
  setUser: (profile: Profile | null) => void;
};

const SessionContext = createContext<Session | null>(null);

export function SessionProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<Profile | null>(null);
  const [loading, setLoading] = useState(true);
  const [initialError, setInitialError] = useState('');
  useEffect(() => {
    let active = true;
    function expire() {
      setInitialError('Сессия истекла. Войдите снова.');
      setUser(null);
    }
    window.addEventListener('skillroute-session-expired', expire);
    api.me().then((profile) => {
      if (active) setUser(profile);
    }).catch((error: unknown) => {
      if (active && !(error instanceof ApiError && error.status === 401)) setInitialError(problemMessage(error));
    }).finally(() => {
      if (active) setLoading(false);
    });
    return () => {
      active = false;
      window.removeEventListener('skillroute-session-expired', expire);
    };
  }, []);

  return <SessionContext.Provider value={{ user, loading, initialError, setUser: profile => { setInitialError(''); setUser(profile); } }}>{children}</SessionContext.Provider>;
}

export function useSession() {
  const context = useContext(SessionContext);
  if (context === null) throw new Error('SessionProvider is required.');
  return context;
}
