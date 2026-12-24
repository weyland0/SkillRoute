import { request } from "../../shared/api";
import type { SimulationSession } from "../simulator/simulatorApi";
export type Overview = {
  employeeCount: number;
  scenarioCount: number;
  sessionCount: number;
  evaluatedCount: number;
  averageScore: number | null;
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
      scorePercent: number;
      provider: string;
      result: NonNullable<SimulationSession["evaluation"]>["result"];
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
  history: {
    items: {
      id: string;
      employeeId: string;
      employeeName: string;
      scenarioId: string;
      scenarioTitle: string;
      startedAtUtc: string;
      status: string;
      evaluationStatus: string;
      messageCount: number;
      scorePercent: number | null;
    }[];
    nextOffset: number | null;
  };
  scenarios: { id: string; title: string }[];
};
export const reportsApi = {
  overview: () => request<Overview>("/reports/overview"),
  sales: (own: boolean, query = "") =>
    request<SalesReport>(
      (own ? "/my-reports" : "/reports") +
        "/sales-performance" +
        (query ? "?" + query : ""),
    ),
};
