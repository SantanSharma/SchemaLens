/**
 * Mirror of the normalized domain model (spec §7). The TypeScript shapes
 * here are the contract between SchemaLens.Api and the React cockpit.
 */

export type ChangeAction = "Add" | "Drop" | "Alter" | "Rename" | "NoOp";

export type RiskLevel = "Low" | "Medium" | "High" | "Critical";

export type ObjectType =
  | "Table"
  | "View"
  | "StoredProcedure"
  | "Function"
  | "Index"
  | "Constraint"
  | "Schema"
  | "Sequence"
  | "User"
  | "Role"
  | "Permission"
  | "Trigger"
  | "Synonym"
  | "Other";

export type WarningSeverity = "Info" | "Warning" | "Error";

export interface EngineInfo {
  name: string;
  version: string;
}

export interface Summary {
  total: number;
  add: number;
  drop: number;
  alter: number;
  rename: number;
  riskLow: number;
  riskMedium: number;
  riskHigh: number;
  riskCritical: number;
}

export interface Warning {
  severity: WarningSeverity;
  message: string;
  objectName?: string;
  code?: string;
}

export interface ChangeItem {
  id: string;
  objectType: ObjectType;
  schema: string;
  name: string;
  action: ChangeAction;
  risk: RiskLevel;
  summary: string;
  sourceSql: string;
  targetSql: string;
  notes?: string[];
  warnings?: Warning[];
}

export interface CompareResult {
  engine: EngineInfo;
  summary: Summary;
  changes: ChangeItem[];
  warnings: Warning[];
}

export interface CompareResultEnvelope {
  sessionId: string;
  sourceLabel: string;
  targetLabel: string;
  createdAt: string;
  result: CompareResult;
}
