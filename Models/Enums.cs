namespace Panda.Models;

// Stored as numbers: add new values at the end only.
public enum ItemKind { Procedure, Table, Data }

public enum ItemStatus { Identical, AlphaOnly, BetaOnly, Different, NotCompared }

public enum ComparisonState { Running, Completed, Cancelled, Failed }

public enum InsertMode { Insert, InsertIfNotExists, InsertOrUpdate, DeleteThenInsert }
