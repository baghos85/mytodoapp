/** `GET /api/v1/auth/me` response (SPEC 4.4, endpoint 4). */
export interface CurrentUser {
  id: string;
  email: string;
}

/** Request body of `register` and `login` (SPEC 4.4, endpoints 1 and 2). */
export interface Credentials {
  email: string;
  password: string;
}
