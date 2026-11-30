/**
 * `409` from deleting a list or the account: another device changed the data meanwhile and nothing was
 * deleted (SPEC 4.4, 4.5, 6.5).
 */
export const DELETE_CONFLICT_MESSAGE =
  'This changed on another device. Please check and try again.';
