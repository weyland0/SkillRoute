import { request } from '../../shared/api';
import type { SimulationSession } from '../simulator/simulatorApi';
export type Page<T> = { items: T[]; nextOffset: number | null };
export type Metrics = {
  assignmentCount: number;
  notStartedCount: number;
  inProgressCount: number;
  completedCount: number;
  startedCount: number;
  averageProgress: number | null;
  completionRate: number | null;
  diagnosticCount: number;
  averageDiagnosticScore: number | null;
  testedLessonCount: number;
  averageBestTestScore: number | null;
};
export type Program = {
  id: string;
  title: string;
  description: string;
  lessons: { id: string; title: string }[];
};
export type Employee = {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
  isActive: boolean;
  organizationName: string;
};
export type Assignment = {
  id: string;
  programId: string;
  employeeId: string;
  assignedAtUtc: string;
  completedAtUtc: string | null;
  status: string;
  lessonCount: number;
  passedLessonsCount: number;
  progressPercent: number;
  diagnosticScorePercent: number | null;
  diagnosticCompletedAtUtc: string | null;
  averageBestTestScore: number | null;
};
export type AssignmentRow = { assignment: Assignment; programTitle: string; employeeName: string };
export type ProgramRow = { program: Program; metrics: Metrics };
export type EmployeeRow = { employee: Employee; metrics: Metrics };
export type Overview = { employeeCount: number; publishedProgramCount: number; learning: Metrics };
export type ProgramReport = ProgramRow & {
  lessons: {
    lessonId: string;
    title: string;
    attemptedCount: number;
    passedCount: number;
    averageBestScore: number | null;
    exhaustedCount: number;
  }[];
  assignments: Page<AssignmentRow>;
};
export type EmployeeReport = EmployeeRow & { assignments: Page<AssignmentRow> };
export type SalesSession = {
  id: string;
  assignmentId: string;
  programId: string;
  employeeId: string;
  scenarioId: string;
  scenarioTitle: string;
  programTitle: string;
  employeeName: string;
  startedAtUtc: string;
  completedAtUtc: string | null;
  status: string;
  evaluationStatus: string;
  messageCount: number;
  scorePercent: number | null;
};
export type SalesReport = {
  metrics: {
    sessionCount: number;
    completedCount: number;
    evaluatedCount: number;
    failedCount: number;
    averageScore: number | null;
    bestScore: number | null;
    latest: {
      sessionId: string;
      assignmentId: string;
      employeeId: string;
      programId: string;
      scenarioId: string;
      startedAtUtc: string;
      scorePercent: number;
      provider: string;
      result: NonNullable<SimulationSession['evaluation']>['result'];
    } | null;
  };
  criteria: {
    code: string;
    name: string;
    averageScore: number | null;
    sampleCount: number;
    needsPractice: boolean | null;
  }[];
  weakSkillThreshold: number;
  history: Page<SalesSession>;
  scenarios: { id: string; title: string }[];
};
export type AssignmentReport = {
  employee: Employee;
  program: Program;
  learning: {
    assignment: Assignment;
    lessons: {
      id: string;
      title: string;
      status: string;
      bestScorePercent: number | null;
      attemptsUsed: number;
      passedAtUtc: string | null;
    }[];
    diagnosticTopics: { lessonId: string; title: string; scorePercent: number; priority: boolean }[];
    attempts: {
      lessonId: string;
      number: number;
      scorePercent: number;
      passed: boolean;
      submittedAtUtc: string;
    }[];
  };
  sales: SalesReport;
};
const get = <T>(path: string, query = '') => request<T>(path + (query ? '?' + query : ''));
export const reportsApi = {
  overview: (q = '') => get<Overview>('/reports/overview', q),
  programs: (q = '') => get<Page<ProgramRow>>('/reports/programs', q),
  program: (id: string, q = '') => get<ProgramReport>('/reports/programs/' + id, q),
  employees: (q = '') => get<Page<EmployeeRow>>('/reports/employees', q),
  employee: (id: string, q = '') => get<EmployeeReport>('/reports/employees/' + id, q),
  mine: (q = '') => get<EmployeeReport>('/my-reports/overview', q),
  assignment: (id: string, own: boolean, q = '') =>
    get<AssignmentReport>((own ? '/my-reports' : '/reports') + '/assignments/' + id, q),
  sales: (own: boolean, q = '', employeeId?: string) =>
    get<SalesReport>(
      own
        ? '/my-reports/sales-performance'
        : employeeId
          ? `/reports/employees/${employeeId}/sales-performance`
          : '/reports/sales-performance',
      q,
    ),
};
