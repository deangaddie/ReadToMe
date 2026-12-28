import { use } from '@app/core/services';
import { ApiClient } from './api-client';
import type {
  CoverImageResponse,
  CreateProjectResponse,
  ManualImportRequest,
  BookNodeLevel,
  CheckpointRequestState,
  NodeStatusSummaryDto,
  ProjectDetailDto,
  ProjectStatusDto,
  ProjectSummary,
  UpdateProjectRequest,
} from './schema';
import type { CreateProjectRequest, Guid, PipelineStepId } from './dtos';

/** Cover uploads the host accepts (`ProjectEndpoints.SaveCoverAsync`): same list, same limit. */
export const COVER_ACCEPT = '.jpg,.jpeg,.png,.webp';
export const COVER_MAX_BYTES = 10 * 1024 * 1024;

/** Book files `POST /api/projects` reads; anything else is a Text import the reader rejects. */
export const BOOK_ACCEPT = '.epub,.txt,.fountain';
export const BOOK_MAX_BYTES = 100 * 1024 * 1024;

/**
 * `ProjectEndpoints.cs`: the project catalog, create-from-upload, delete, import, metadata,
 * narrator-only policy and cover image; Pipeline step checkpoints (`CheckpointEndpoints.cs`).
 */
export class ProjectsApi {
  private readonly api = use(ApiClient);

  list(): Promise<ProjectSummary[]> {
    return this.api.get('/api/projects');
  }

  /** 201 with the new folder name; 400 when title/file are missing, 422 when the reader rejects the file. */
  create(request: CreateProjectRequest): Promise<CreateProjectResponse> {
    const form = new FormData();
    form.set('title', request.title);
    form.set('bookTitle', request.bookTitle ?? '');
    form.set('author', request.author ?? '');
    form.set('file', request.file, request.file.name);
    return this.api.postForm('/api/projects', {}, form);
  }

  get(folder: string): Promise<ProjectDetailDto> {
    return this.api.get('/api/projects/{folder}', { path: { folder } });
  }

  delete(folder: string): Promise<void> {
    return this.api.delete('/api/projects/{folder}', { path: { folder } });
  }

  /**
   * Reads the stored book file into structure; `reread` clears existing content first. `detectScripts`
   * is remembered for later imports; left out, the book's own setting holds. 422 on reader failure.
   */
  import(folder: string, reread = false, detectScripts?: boolean): Promise<void> {
    return this.api.post('/api/projects/{folder}/import', {
      path: { folder },
      body: { reread, ...(detectScripts === undefined ? {} : { detectScripts }) },
    });
  }

  /** Re-splits the stored file by hand-chosen rules, replacing existing content. 400 on a bad form, 422 on reader failure. */
  importManually(folder: string, request: ManualImportRequest): Promise<void> {
    return this.api.post('/api/projects/{folder}/import/manual', {
      path: { folder },
      body: request,
    });
  }

  /** Title / book title / author; 400 when a sent title is blank. Returns the updated detail. */
  update(folder: string, request: UpdateProjectRequest): Promise<ProjectDetailDto> {
    return this.api.patch('/api/projects/{folder}', { path: { folder }, body: request });
  }

  setNarratorOnlyMode(folder: string, enabled: boolean): Promise<void> {
    return this.api.put('/api/projects/{folder}/narrator-only-mode', {
      path: { folder },
      body: { enabled },
    });
  }

  /** Multipart `file`; 400 for a type outside {@link COVER_ACCEPT} or over {@link COVER_MAX_BYTES}. */
  uploadCover(folder: string, file: File): Promise<CoverImageResponse> {
    const form = new FormData();
    form.set('file', file, file.name);
    return this.api.putForm('/api/projects/{folder}/cover', { path: { folder } }, form);
  }

  deleteCover(folder: string): Promise<void> {
    return this.api.delete('/api/projects/{folder}/cover', { path: { folder } });
  }

  /** Whole-project roll-up (`ProjectStatusEndpoints.cs`); the hub's `nodeStatus` deltas keep `nodes` current. */
  status(folder: string): Promise<ProjectStatusDto> {
    return this.api.get('/api/projects/{folder}/status', { path: { folder } });
  }

  nodeStatus(folder: string, level: BookNodeLevel, id: Guid): Promise<NodeStatusSummaryDto> {
    return this.api.get('/api/projects/{folder}/nodes/{level}/{id}/status', {
      path: { folder, level, id },
    });
  }

  /**
   * Confirms, skips or (`open`) reopens a Pipeline step. 204 even when nothing changed; the
   * refreshed status arrives through the `Checkpoints` receipt. 422 outside the step's states or
   * before the book is read.
   */
  setCheckpoint(
    folder: string,
    step: PipelineStepId,
    state: CheckpointRequestState,
  ): Promise<void> {
    return this.api.put('/api/projects/{folder}/checkpoints/{step}', {
      path: { folder, step },
      body: { state },
    });
  }
}

/** `/api/projects/{folder}` with the folder segment encoded; shared by every project-scoped service. */
export function projectUrl(folder: string): string {
  return `/api/projects/${encodeURIComponent(folder)}`;
}
