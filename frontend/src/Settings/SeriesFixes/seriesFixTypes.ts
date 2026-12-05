// The Series Fixes page's answers (SeriesFixPage on the server).

interface SeriesFixUse {
  requestId: number;
  label: string;
}

export interface SeriesFixEntry {
  name: string;
  description: string;
  app: string;
  title: string;
  idName: string;
  externalId: number;
  mustContain: string[];
  mustNotContain: string[];
  added: boolean;
  uses: SeriesFixUse[];
}

export interface SeriesFixConnection {
  id: number;
  name: string;
  app: string;
}

export interface SeriesFixPageModel {
  fixes: SeriesFixEntry[];
  connections: SeriesFixConnection[];
  canFile: boolean;
}

export interface SeriesFixTitle {
  externalId: number;
  title: string;
}

export interface SeriesFixTerms {
  mustContain: string[];
  mustNotContain: string[];
}

export interface SeriesFixSubmission extends SeriesFixTerms {
  connectionId: number;
  externalId: number;
  name: string;
  description: string;
  why: string;
}

export interface SeriesFixIssue {
  title: string;
  body: string;
  labels: string[];
}
