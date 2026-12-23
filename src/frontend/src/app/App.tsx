import { useState, type ReactNode } from 'react';
import { Link, Navigate, Outlet, Route, Routes, useNavigate } from 'react-router-dom';
import { api, problemMessage } from '../shared/api';
import { ChangePassword, Login, Register } from '../features/identity/AuthPages';
import { AddEmployee, ManagerHome } from '../features/organizations/OrganizationPages';
import { DocumentDetails, KnowledgeBase } from '../features/knowledge/KnowledgePages';
import { ProgramList, NewProgram } from '../features/designer/ProgramPages';
import { ProgramDetails } from '../features/designer/ProgramDetails';
import { LearningList, AssignmentDetails, LessonPage, QuizPage, AssignProgram } from '../features/learning/LearningPages';
import { ScenarioList, ScenarioEditor, PracticeHome, SimulationChat, SimulationResults } from '../features/simulator/SimulatorPages';
import { AnalyticsHome, ReportIndex, ProgramReportPage, EmployeeReportPage, AssignmentReportPage, SalesReportPage } from '../features/reporting/ReportPages';
import { useSession } from './Session';

export function App() {
  const { loading } = useSession();
  if (loading) return <main className="loading" role="status">Загружаем SkillRoute…</main>;
  return (
    <Routes>
      <Route element={<PublicArea />}>
        <Route path="/login" element={<Login />} />
        <Route path="/register" element={<Register />} />
      </Route>
      <Route element={<PrivateArea />}>
        <Route index element={<Home />} />
        <Route path="/reports" element={<ManagerOnly><AnalyticsHome /></ManagerOnly>} />
        <Route path="/reports/programs" element={<ManagerOnly><ReportIndex kind="programs" /></ManagerOnly>} />
        <Route path="/reports/employees" element={<ManagerOnly><ReportIndex kind="employees" /></ManagerOnly>} />
        <Route path="/reports/programs/:id" element={<ManagerOnly><ProgramReportPage /></ManagerOnly>} />
        <Route path="/reports/employees/:id" element={<ManagerOnly><EmployeeReportPage /></ManagerOnly>} />
        <Route path="/reports/assignments/:id" element={<ManagerOnly><AssignmentReportPage /></ManagerOnly>} />
        <Route path="/reports/sales-performance" element={<ManagerOnly><SalesReportPage /></ManagerOnly>} />
        <Route path="/my-results" element={<EmployeeOnly><EmployeeReportPage own /></EmployeeOnly>} />
        <Route path="/my-results/assignments/:id" element={<EmployeeOnly><AssignmentReportPage own /></EmployeeOnly>} />
        <Route path="/simulator/scenarios" element={<ManagerOnly><ScenarioList /></ManagerOnly>} />
        <Route path="/simulator/scenarios/new" element={<ManagerOnly><ScenarioEditor /></ManagerOnly>} />
        <Route path="/simulator/scenarios/:id" element={<ManagerOnly><ScenarioEditor /></ManagerOnly>} />
        <Route path="/simulator/results" element={<ManagerOnly><SimulationResults /></ManagerOnly>} />
        <Route path="/simulator/sessions/:id" element={<LearningAccess><SimulationChat /></LearningAccess>} />
        <Route path="/learning/:id/simulator" element={<EmployeeOnly><PracticeHome /></EmployeeOnly>} />
        <Route path="/assignments" element={<ManagerOnly><LearningList /></ManagerOnly>} />
        <Route path="/assignments/new" element={<ManagerOnly><AssignProgram /></ManagerOnly>} />
        <Route path="/assignments/:id" element={<ManagerOnly><AssignmentDetails /></ManagerOnly>} />
        <Route path="/learning/:id" element={<EmployeeOnly><AssignmentDetails /></EmployeeOnly>} />
        <Route path="/learning/:id/diagnostic" element={<EmployeeOnly><QuizPage /></EmployeeOnly>} />
        <Route path="/learning/:id/lessons/:lessonId" element={<EmployeeOnly><LessonPage /></EmployeeOnly>} />
        <Route path="/learning/:id/lessons/:lessonId/quiz" element={<EmployeeOnly><QuizPage /></EmployeeOnly>} />
        <Route path="/change-password" element={<ChangePassword />} />
        <Route path="/employees/new" element={<ManagerOnly><AddEmployee /></ManagerOnly>} />
        <Route path="/documents" element={<ManagerOnly><KnowledgeBase /></ManagerOnly>} />
        <Route path="/documents/:id" element={<ManagerOnly><DocumentDetails /></ManagerOnly>} />
        <Route path="/programs" element={<ManagerOnly><ProgramList /></ManagerOnly>} />
        <Route path="/programs/new" element={<ManagerOnly><NewProgram /></ManagerOnly>} />
        <Route path="/programs/:id" element={<ManagerOnly><ProgramDetails /></ManagerOnly>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

function Brand() {
  return <Link to="/" className="brand"><span className="brand-mark" aria-hidden="true">S</span>SkillRoute</Link>;
}

function PublicArea() {
  const { user } = useSession();
  if (user) return <Navigate to="/" replace />;
  return (
    <main className="entry">
      <aside className="entry-side">
        <Brand />
        <div className="entry-message">
          <h1>Рабочее пространство вашей команды</h1>
          <p>Управляйте доступом сотрудников к корпоративному обучению.</p>
        </div>
      </aside>
      <section className="entry-content"><Outlet /></section>
    </main>
  );
}

function PrivateArea() {
  const { user, setUser } = useSession();
  const navigate = useNavigate();
  const [logoutError, setLogoutError] = useState('');
  const [loggingOut, setLoggingOut] = useState(false);
  if (!user) return <Navigate to="/login" replace />;

  async function logout() {
    setLoggingOut(true);
    setLogoutError('');
    try {
      await api.logout();
      setUser(null);
      navigate('/login', { replace: true });
    } catch (error) {
      setLogoutError(problemMessage(error));
    } finally {
      setLoggingOut(false);
    }
  }

  return (
    <>
      <header className="header"><div className="header-inner">
        <Brand />
        <nav className="account-nav" aria-label="Учётная запись">
          {!user.mustChangePassword && user.role === 'manager' && <Link to="/documents">База знаний</Link>}
          {!user.mustChangePassword && user.role === 'manager' && <Link to="/programs">Учебные программы</Link>}
          {!user.mustChangePassword && user.role === 'manager' && <Link to="/assignments">Назначения</Link>}
          {!user.mustChangePassword && user.role === 'manager' && <Link to="/simulator/scenarios">Переговоры</Link>}
          {!user.mustChangePassword && <Link to={user.role === 'manager' ? '/reports' : '/my-results'}>{user.role === 'manager' ? 'Аналитика' : 'Мои результаты'}</Link>}
          <span className="account-name">{user.firstName} {user.lastName}</span>
          {!user.mustChangePassword && <Link to="/change-password">Пароль</Link>}
          <button type="button" className="button button-outline" onClick={logout} disabled={loggingOut}>Выйти</button>
        </nav>
      </div></header>
      <main className="workspace">
        {logoutError && <p className="notice error" role="alert">{logoutError}</p>}
        <Outlet />
      </main>
    </>
  );
}

function Home() {
  const { user } = useSession();
  if (!user) return null;
  if (user.mustChangePassword) return <Navigate to="/change-password" replace />;
  return user.role === 'manager' ? <ManagerHome user={user} /> : <LearningList />;
}

function ManagerOnly({ children }: { children: ReactNode }) {
  const { user } = useSession();
  if (user?.mustChangePassword) return <Navigate to="/change-password" replace />;
  return user?.role === 'manager' ? children : <Navigate to="/" replace />;
}

function EmployeeOnly({ children }: { children: ReactNode }) {
  const { user } = useSession();
  if (user?.mustChangePassword) return <Navigate to="/change-password" replace />;
  return user?.role === 'employee' ? children : <Navigate to="/" replace />;
}

function LearningAccess({ children }: { children: ReactNode }) {
  const { user } = useSession();
  return user?.mustChangePassword ? <Navigate to="/change-password" replace /> : children;
}
