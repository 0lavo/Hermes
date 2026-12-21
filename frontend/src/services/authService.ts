import { api } from './api'

export interface AuthUser {
  id: number
  name: string
  email: string
}

export interface AuthResponse {
  user: AuthUser
  token: string
}

export interface LoginRequest {
  email: string
  password: string
}

export interface RegisterRequest {
  name: string
  email: string
  password: string
}

export interface MessageResponse {
  message: string
}

async function postPublic<T>(path: string, data: object, signal?: AbortSignal): Promise<T> {
  const response = await api.post<T>(path, data, { headers: { Authorization: false }, signal })
  return response.data
}

export function login(credentials: LoginRequest, signal?: AbortSignal): Promise<AuthResponse> {
  return postPublic('/auth/login', credentials, signal)
}

export function register(data: RegisterRequest, signal?: AbortSignal): Promise<MessageResponse> {
  return postPublic('/auth/register', data, signal)
}

export function loginWithGoogle(idToken: string, signal?: AbortSignal): Promise<AuthResponse> {
  return postPublic('/auth/google', { idToken }, signal)
}

export function requestEmailCode(email: string, signal?: AbortSignal): Promise<MessageResponse> {
  return postPublic('/auth/email/request', { email }, signal)
}

export function confirmEmail(email: string, code: string, signal?: AbortSignal): Promise<MessageResponse> {
  return postPublic('/auth/email/confirm', { email, code }, signal)
}

export function requestPasswordCode(email: string, signal?: AbortSignal): Promise<MessageResponse> {
  return postPublic('/auth/password/request', { email }, signal)
}

export function resetPassword(
  email: string,
  code: string,
  newPassword: string,
  signal?: AbortSignal,
): Promise<MessageResponse> {
  return postPublic('/auth/password/reset', { email, code, newPassword }, signal)
}

export async function getCurrentUser(token?: string): Promise<AuthUser> {
  const response = await api.get<AuthUser>('/auth/me', token
    ? { headers: { Authorization: `Bearer ${token}` } }
    : undefined)
  return response.data
}
