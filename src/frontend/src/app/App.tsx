import { type ReactNode } from "react";
import {
  Link,
  Navigate,
  Outlet,
  Route,
  RouterProvider,
  createBrowserRouter,
  createRoutesFromElements,
  useParams,
} from "react-router-dom";
import { PrivateArea, ProfilePage, Dashboard } from "./Layout";
import {
  ChangePassword,
  Login,
  Register,
} from "../features/identity/AuthPages";
import {
  AddEmployee,
  ManagerHome,
} from "../features/organizations/OrganizationPages";
import {
  DocumentDetails,
  KnowledgeBase,
} from "../features/knowledge/KnowledgePages";
import {
  ScenarioList,
  ScenarioEditor,
  PracticeHome,
  SimulationChat,
} from "../features/simulator/SimulatorPages";
import { SalesReportPage } from "../features/reporting/ReportPages";
import { useSession } from "./Session";

const router = createBrowserRouter(
  createRoutesFromElements(
    <>
      <Route element={<PublicArea />}>
        <Route path="/login" element={<Login />} />
        <Route path="/register" element={<Register />} />
      </Route>
      <Route element={<PrivateArea />}>
        <Route index element={<Home />} />
        <Route
          path="/employees"
          element={
            <ManagerOnly>
              <Staff />
            </ManagerOnly>
          }
        />
        <Route
          path="/employees/new"
          element={
            <ManagerOnly>
              <AddEmployee />
            </ManagerOnly>
          }
        />
        <Route
          path="/profile"
          element={
            <OrganizationAccess>
              <ProfilePage />
            </OrganizationAccess>
          }
        />
        <Route path="/change-password" element={<ChangePassword />} />
        <Route
          path="/documents"
          element={
            <ManagerOnly>
              <KnowledgeBase />
            </ManagerOnly>
          }
        />
        <Route
          path="/documents/:id"
          element={
            <ManagerOnly>
              <DocumentDetails />
            </ManagerOnly>
          }
        />
        <Route
          path="/simulator/scenarios"
          element={
            <ManagerOnly>
              <ScenarioList />
            </ManagerOnly>
          }
        />
        <Route
          path="/simulator/scenarios/new"
          element={
            <ManagerOnly>
              <ResourcePage kind="scenario" />
            </ManagerOnly>
          }
        />
        <Route
          path="/simulator/scenarios/:id"
          element={
            <ManagerOnly>
              <ResourcePage kind="scenario" />
            </ManagerOnly>
          }
        />
        <Route
          path="/simulator/results"
          element={
            <ManagerOnly>
              <SalesReportPage />
            </ManagerOnly>
          }
        />
        <Route
          path="/simulator/sessions/:id"
          element={
            <OrganizationAccess>
              <ResourcePage kind="chat" />
            </OrganizationAccess>
          }
        />
        <Route
          path="/practice"
          element={
            <EmployeeOnly>
              <PracticeHome />
            </EmployeeOnly>
          }
        />
        <Route
          path="/conversations"
          element={
            <EmployeeOnly>
              <PracticeHome conversations />
            </EmployeeOnly>
          }
        />
        <Route
          path="/my-results"
          element={
            <EmployeeOnly>
              <SalesReportPage own />
            </EmployeeOnly>
          }
        />
        <Route
          path="/reports"
          element={
            <ManagerOnly>
              <SalesReportPage />
            </ManagerOnly>
          }
        />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </>,
  ),
);
export function App() {
  const { loading } = useSession();
  if (loading)
    return (
      <main className="loading" role="status">
        Загружаем SkillRoute…
      </main>
    );
  return <RouterProvider router={router} />;
}
function Staff() {
  const { user } = useSession();
  return user && <ManagerHome user={user} />;
}

function ResourcePage({ kind }: { kind: "scenario" | "chat" }) {
  const { id = "new" } = useParams();
  return kind === "scenario" ? (
    <ScenarioEditor key={id} />
  ) : (
    <SimulationChat key={id} />
  );
}

function Brand() {
  return (
    <Link to="/" className="brand">
      <span className="brand-mark" aria-hidden="true">
        S
      </span>
      SkillRoute
    </Link>
  );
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
          <p>Готовьте команду к реальным переговорам с ИИ-клиентом.</p>
        </div>
      </aside>
      <section className="entry-content">
        <Outlet />
      </section>
    </main>
  );
}

function Home() {
  const { user } = useSession();
  if (!user) return null;
  if (user.mustChangePassword)
    return <Navigate to="/change-password" replace />;
  return user.role === "manager" ? <Dashboard /> : <PracticeHome />;
}

function ManagerOnly({ children }: { children: ReactNode }) {
  const { user } = useSession();
  if (user?.mustChangePassword)
    return <Navigate to="/change-password" replace />;
  return user?.role === "manager" ? (
    children
  ) : (
    <Navigate to="/" replace state={{ accessDenied: true }} />
  );
}

function EmployeeOnly({ children }: { children: ReactNode }) {
  const { user } = useSession();
  if (user?.mustChangePassword)
    return <Navigate to="/change-password" replace />;
  return user?.role === "employee" ? (
    children
  ) : (
    <Navigate to="/" replace state={{ accessDenied: true }} />
  );
}

function OrganizationAccess({ children }: { children: ReactNode }) {
  const { user } = useSession();
  return user?.mustChangePassword ? (
    <Navigate to="/change-password" replace />
  ) : (
    children
  );
}
