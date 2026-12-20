import { request } from '../../shared/api';

export type KnowledgeDocument = {
  id: string;
  fileName: string;
  fileExtension: '.pdf' | '.docx';
  mediaType: string;
  sizeBytes: number;
  status: 'ready';
  createdAt: string;
  processedAt: string;
};

type DocumentPage = { items: KnowledgeDocument[]; nextCursor: string | null };
export type DocumentPreview = { documentId: string; text: string; characterCount: number; truncated: boolean };

export const documentsApi = {
  list: (signal: AbortSignal, cursor?: string) =>
    request<DocumentPage>('/documents' + (cursor ? '?cursor=' + encodeURIComponent(cursor) : ''), 'GET', undefined, { signal }),
  get: (id: string, signal: AbortSignal) =>
    request<KnowledgeDocument>('/documents/' + encodeURIComponent(id), 'GET', undefined, { signal }),
  preview: (id: string, signal: AbortSignal) =>
    request<DocumentPreview>('/documents/' + encodeURIComponent(id) + '/preview', 'GET', undefined, { signal }),
  upload: (file: File, uploadKey: string, signal: AbortSignal) => {
    const form = new FormData();
    form.set('file', file);
    return request<KnowledgeDocument>('/documents', 'POST', form, { uploadKey, signal });
  },
  download: (id: string, signal: AbortSignal) =>
    request<Blob>('/documents/' + encodeURIComponent(id) + '/download', 'GET', undefined, { blob: true, signal }),
  delete: (id: string, signal: AbortSignal) =>
    request<void>('/documents/' + encodeURIComponent(id), 'DELETE', undefined, { signal }),
};
