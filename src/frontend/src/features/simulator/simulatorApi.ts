import { request } from "../../shared/api";
export type Scenario = {
  id: string;
  documentIds: string[];
  status: string;
  version: number;
  title: string;
  description: string;
  employeeGoal: string;
  customerRole: string;
  situation: string;
  customerBehavior: string;
  customerNeeds: string;
  objections: string[];
  openingMessage: string;
};
export type AvailableScenario = Pick<
  Scenario,
  "id" | "title" | "description" | "employeeGoal"
> & {
  remainingSessions: number;
  activeSessionId: string | null;
};
export type Criterion = {
  code: string;
  score: number;
  explanation: string;
  evidenceMessageNumbers: number[];
};
export type SimulationSession = {
  id: string;
  scenarioId: string;
  employeeId: string;
  employeeName: string;
  title: string;
  employeeGoal: string;
  customerRole: string;
  status: string;
  startedAtUtc: string;
  completedAtUtc: string | null;
  evaluationStatus: string;
  evaluationError: string | null;
  evaluationAttempts: number;
  retryAfterUtc: string | null;
  remainingMessages: number;
  remainingSessions: number;
  maxMessageCharacters: number;
  remainingEvaluationAttempts: number;
  provider: string;
  messages: {
    id: string;
    sequenceNumber: number;
    role: string;
    content: string;
    createdAtUtc: string;
  }[];
  evaluation: {
    modelName: string;
    provider: string;
    totalScore: number;
    scorePercent: number;
    createdAtUtc: string;
    result: {
      criteria: Criterion[];
      strengths: string[];
      weaknesses: string[];
      recommendations: string[];
      summary: string;
    };
  } | null;
};
export type SimulationPage<T> = { items: T[]; nextOffset: number | null };
export const simulatorApi = {
  scenarios: (offset = 0) =>
    request<SimulationPage<Scenario>>("/simulator/scenarios?offset=" + offset),
  scenario: (id: string) => request<Scenario>("/simulator/scenarios/" + id),
  save: (input: Omit<Scenario, "id" | "status">, id?: string) =>
    request<Scenario>(
      "/simulator/scenarios" + (id ? "/" + id : ""),
      id ? "PUT" : "POST",
      input,
    ),
  activate: (s: Scenario) =>
    request<Scenario>(`/simulator/scenarios/${s.id}/activate`, "POST", {
      version: s.version,
    }),
  archive: (s: Scenario) =>
    request<Scenario>(`/simulator/scenarios/${s.id}/archive`, "POST", {
      version: s.version,
    }),
  available: () =>
    request<AvailableScenario[]>("/simulator/available-scenarios"),
  history: (offset = 0) =>
    request<SimulationPage<SimulationSession>>(
      "/simulator/my-sessions?offset=" + offset,
    ),
  results: (offset = 0) =>
    request<SimulationPage<SimulationSession>>(
      "/simulator/results?offset=" + offset,
    ),
  start: (scenarioId: string, requestId: string) =>
    request<SimulationSession>("/simulator/sessions", "POST", {
      scenarioId,
      requestId,
    }),
  session: (id: string) =>
    request<SimulationSession>("/simulator/sessions/" + id),
  send: (id: string, clientMessageId: string, text: string) =>
    request<SimulationSession>(`/simulator/sessions/${id}/messages`, "POST", {
      clientMessageId,
      text,
    }),
  complete: (id: string) =>
    request<SimulationSession>(`/simulator/sessions/${id}/complete`, "POST"),
  retry: (id: string) =>
    request<SimulationSession>(
      `/simulator/sessions/${id}/evaluation/retry`,
      "POST",
    ),
};
