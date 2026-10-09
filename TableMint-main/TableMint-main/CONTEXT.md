# TableMint

TableMint lets people define the structure of a data collection and then manage entries that conform to that structure.

## Language

**Table**:
A user-defined data collection that owns an ordered set of Field Definitions and its Records.
_Avoid_: Sheet, form, database

**Table Schema**:
The current ordered set of active Field Definitions that determines which values a Table's Records may contain.
_Avoid_: Database schema, physical table definition

**Schema Version**:
A monotonically increasing identifier for a Table Schema that changes whenever Record interpretation or validation changes.
_Avoid_: Record version, application version

**Field Definition**:
A named part of a Table's structure that defines one value's meaning and accepted shape. A Field Definition belongs to exactly one Table.
_Avoid_: Column, property

**Field Key**:
The immutable, human-readable identity of a Field Definition used to address its value within Record data.
_Avoid_: Field label, column name

**Record**:
One entry in a Table, containing values addressed by that Table's Field Definitions.
_Avoid_: Row, submission

**Select Option**:
An allowed value for a SingleSelect Field Definition, identified by an immutable value and presented with a changeable label.
_Avoid_: Choice text, enum member

**Schema Suggestion**:
An optional proposal of Field Definitions inferred from field names and sample values. It never changes a Table until a user accepts it.
_Avoid_: Automatic schema, AI-generated table

**Tenant**:
The internal data-isolation boundary for one Workspace. Every Table and Record belongs to exactly one Tenant.
_Avoid_: User, account, team

**Workspace**:
A user-facing collaboration space whose Tables and Records are shared by its Members and isolated from every other Workspace.
_Avoid_: Tenant (in the user interface), account

**Workspace Member**:
The association between an authenticated User and one Workspace, including that User's role there. A User may be a Member of multiple Workspaces with a different role in each.
_Avoid_: Authgear role, account
