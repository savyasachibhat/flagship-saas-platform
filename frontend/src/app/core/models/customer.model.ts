export interface Customer {
  id: string;
  name: string;
  email: string;
  createdAtUtc: string;
}

export interface CreateCustomerRequest {
  name: string;
  email: string;
}

export interface CustomerImportRowError {
  rowNumber: number;
  error: string;
}

export interface CustomerImportSummary {
  importedCount: number;
  failedCount: number;
  errors: CustomerImportRowError[];
}
