import { request } from '../../shared/api';

export type Status = 'draft' | 'published';
export type GenerationSettings = {
  provider: 'fake' | 'groq'; available: boolean; maxDocuments: number; maxLessons: number; maxQuestionsPerLesson: number;
};
export type QuestionInput = { id?: string; text: string; options: string[]; correctOptionIndex: number; explanation: string };
export type LessonInput = { id?: string; title: string; content: string; questions: QuestionInput[] };
export type DraftContent = { title: string; description: string; learningObjectives: string[]; lessons: LessonInput[] };
export type ProgramSummary = { id: string; title: string; description: string; lessonCount: number; status: Status; createdAtUtc: string };
export type Program = Omit<ProgramSummary, 'lessonCount'> & {
  revision: number; generationModel: string; updatedAtUtc: string; publishedAtUtc: string | null;
  learningObjectives: string[];
  sources: { documentId: string; fileName: string }[];
  lessons: (Omit<LessonInput, 'questions'> & {
    id: string; sortOrder: number; questions: (QuestionInput & { id: string; sortOrder: number })[];
  })[];
};
export type GenerationInput = { title: string; learningGoal: string; instructions: string; sourceDocumentIds: string[] };

function path(id: string) { return '/programs/' + encodeURIComponent(id); }

export const programsApi = {
  settings: (signal: AbortSignal) =>
    request<GenerationSettings>('/programs/generation-settings', 'GET', undefined, { signal }),
  list: (status: Status | '', cursor: string | null, signal: AbortSignal) => {
    const parameters = new URLSearchParams();
    if (status) parameters.set('status', status);
    if (cursor) parameters.set('cursor', cursor);
    return request<{ items: ProgramSummary[]; nextCursor: string | null }>('/programs?' + parameters, 'GET', undefined, { signal });
  },
  generate: (input: GenerationInput, key: string, signal: AbortSignal) =>
    request<Program>('/programs/generate', 'POST', input, { uploadKey: key, signal }),
  get: (id: string, signal: AbortSignal) => request<Program>(path(id), 'GET', undefined, { signal }),
  update: (id: string, draft: DraftContent, revision: number, signal: AbortSignal) =>
    request<Program>(path(id), 'PUT', draft, { revision, signal }),
  publish: (id: string, revision: number, signal: AbortSignal) =>
    request<Program>(path(id) + '/publish', 'POST', { reviewConfirmed: true }, { revision, signal }),
  remove: (id: string, revision: number, signal: AbortSignal) =>
    request<void>(path(id), 'DELETE', undefined, { revision, signal }),
};
