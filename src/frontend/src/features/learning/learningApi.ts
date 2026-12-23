import { request } from '../../shared/api';
export type Question = { id: string; text: string; options: string[] };
export type Quiz = { title: string; questions: Question[]; attemptsRemaining: number; passPercent: number };
export type Lesson = { id: string; title: string; content: string; questions: Question[] };
export type Attempt = {
  id: string;
  lessonId: string;
  attemptNumber: number;
  correctAnswersCount: number;
  totalQuestionsCount: number;
  scorePercent: number;
  isPassed: boolean;
  submittedAtUtc: string;
  answers: {
    questionId: string;
    selectedOptionIndex: number;
    isCorrect: boolean;
    correctOptionIndex: number;
    explanation: string;
  }[];
};
export type Assignment = {
  id: string;
  learningProgramId: string;
  employeeId: string;
  employeeName: string;
  title: string;
  description: string;
  learningObjectives: string[];
  assignedAtUtc: string;
  completedAtUtc: string | null;
  status: string;
  progressPercent: number;
  diagnosticScorePercent: number | null;
  lessons: {
    lessonId: string;
    title: string;
    status: string;
    bestScorePercent: number;
    attemptsUsed: number;
  }[];
  recommendations: {
    lessonId: string;
    title: string;
    diagnosticPercent: number;
    priority: boolean;
    recommendationText: string;
  }[];
  attempts: Attempt[];
  passPercent: number;
  maxAttempts: number;
};
export type Page = { items: Assignment[]; nextOffset: number | null };
export const learningApi = {
  list: (manager: boolean, offset = 0, filters = '') =>
    request<Page>((manager ? '/learning-assignments' : '/my-learning') + '?offset=' + offset + filters),
  get: (manager: boolean, id: string) =>
    request<Assignment>((manager ? '/learning-assignments/' : '/my-learning/') + id),
  quiz: (id: string, lesson?: string) =>
    request<Quiz>(`/my-learning/${id}/` + (lesson ? `lessons/${lesson}/quiz` : 'diagnostic')),
  lesson: (id: string, lesson: string) => request<Lesson>(`/my-learning/${id}/lessons/${lesson}`),
  submit: (
    id: string,
    lesson: string | undefined,
    attemptId: string,
    answers: { questionId: string; selectedOptionIndex: number }[],
  ) =>
    request<Assignment>(
      `/my-learning/${id}/` + (lesson ? `lessons/${lesson}/attempts` : 'diagnostic/submit'),
      'POST',
      { attemptId, answers },
    ),
  assign: (learningProgramId: string, employeeIds: string[]) =>
    request<Assignment[]>('/learning-assignments', 'POST', { learningProgramId, employeeIds }),
};
