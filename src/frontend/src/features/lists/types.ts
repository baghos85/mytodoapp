/** `TaskListDto` (SPEC 4.2). */
export interface TaskListDto {
  id: string;
  name: string;
  /** `true` for the Inbox. */
  isDefault: boolean;
  openTaskCount: number;
  createdAt: string;
  updatedAt: string;
}

/** `TaskListCollectionDto` (SPEC 4.2): Inbox first, then by name (SPEC 5.4). */
export interface TaskListCollectionDto {
  items: TaskListDto[];
}
