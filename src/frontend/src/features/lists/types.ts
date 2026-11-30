/** `TaskListDto` (SPEC 4.2). */
export interface TaskListDto {
  id: string;
  name: string;
  /** `true` for the Inbox. */
  isDefault: boolean;
  openTaskCount: number;
  /** Tasks with `isCompleted = true`; exact, not capped at 500 (SPEC 4.2, ADR-027). */
  completedTaskCount: number;
  createdAt: string;
  updatedAt: string;
}

/** `TaskListCollectionDto` (SPEC 4.2): Inbox first, then by name (SPEC 5.4). */
export interface TaskListCollectionDto {
  items: TaskListDto[];
}

/** Body of `POST /task-lists` (create) and `PUT /task-lists/{listId}` (rename), SPEC 4.5. */
export interface TaskListNameRequest {
  /** Required, 1–100 characters after trim (SPEC 5.5). */
  name: string;
}
