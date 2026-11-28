/** `DELETE /api/v1/auth/me` request body (SPEC 4.4, endpoint 21). */
export interface DeleteAccountRequest {
  /** The current password. */
  password: string;
}
