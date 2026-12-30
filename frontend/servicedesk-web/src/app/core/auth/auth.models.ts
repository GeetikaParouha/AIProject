export interface TeamMembership {
  teamId: string;
  teamName: string;
  isLead: boolean;
}

export interface AuthenticatedUser {
  id: string;
  email: string;
  fullName: string;
  employeeId: string;
  roles: string[];
  permissions: string[];
  teams: TeamMembership[];
  managedTeams: TeamMembership[];
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresIn: number;
  user: AuthenticatedUser;
}

export interface ForgotPasswordRequest {
  email: string;
}

export interface ForgotPasswordResponse {
  message: string;
}

export interface ResetPasswordRequest {
  userId: string;
  token: string;
  newPassword: string;
}
