# Repository Instructions

- Create every entity through its static `Create` method. Keep constructors private, including constructors for child entities; aggregate roots should call the child entity's factory.
- Store child entity collections in private readonly `List<T>` fields initialized with `[]`, expose them through `IReadOnlyList<T>` or `IReadOnlyCollection<T>` properties, and mutate them only through the backing fields.
- Declare extension members in C# extension blocks using `extension(...)` for the receiver.
- Map every response DTO in an extension class named for its entity. Do not construct response DTOs in application services or in another entity's extension class.
- Represent file references in response DTOs with `FileMiniRes` for a single file or a collection of `FileMiniRes` for multiple files. Use the shared file mapper for IDs, URLs, and names.
- Every concrete async method must use the `async` keyword and await its asynchronous work. Interface signatures remain `Task`-based.
- Do not hard-code user-facing error or notification messages in services or handlers. Use `ErrorKeys` with `ErrorMessagesFa` for errors and centralized notification templates for notification content; pass template variables to the notification service.
- Keep request validation in FluentValidation validators and entity invariants in entities. Avoid accumulating private validation and response-mapping helpers in service classes.
- Never use the null-forgiving `!` operator to suppress nullability.
- Do not add a newline at the end of edited files.
- Do not create Excalidraw MCP logs or similar log files in the repository.
- Document every controller action with OpenAPI summaries, descriptions, and response metadata consistent with existing controllers.
- Explicitly annotate controller action parameters with `[FromRoute]`, `[FromQuery]`, or `[FromBody]` as appropriate. Use `[FromForm]` or `[FromHeader]` when needed, and leave framework-supplied `CancellationToken` parameters unannotated.
- Do not accept collections directly from the request body in controllers; wrap them in a request DTO.
- At the end of each task, provide a Git Flow commit message in `type(scope): description` format. Do not create a commit unless asked.

## Tests and Specification

- Treat `Docs/source.md` as the source of truth for requirements and expected behavior. Read the relevant sections before implementing or changing a feature.
- Derive test scenarios, inputs, expected outcomes, validation rules, and edge cases from `Docs/source.md`, independently of the current implementation. Do not write or alter tests merely to match existing code or make a failing implementation pass.
- When adding or changing behavior, add or update relevant tests to keep coverage aligned with `Docs/source.md`, run them locally, and validate the implementation against the documented requirements.
- If the implementation disagrees with the specification, fix the implementation. If the specification is unclear, incomplete, or conflicts with an explicit user request, identify the discrepancy and seek clarification rather than inventing requirements or silently changing expected behavior.
- Run tests locally; do not add test jobs to the CI pipeline unless explicitly requested.

## Clean Code and Formatting

- Follow the surrounding code's established style consistently throughout the repository. Study existing patterns before introducing a new convention, and correct clear inconsistencies while preserving behavior.
- Keep class responsibilities separate: repositories compose and execute queries; request validation belongs in FluentValidation validators and entity invariants belong in entities.
- Reuse existing extensions for common operations and response mapping. Use `ToPagedListAsync` for queries that retrieve a page and its total count, preserving any required ordering.
- Keep class members in a predictable order: fields, private constructors, properties, computed properties, static factories, public methods, then private helpers. Group related members together.
- Separate logical stages with one blank line: loading data, validating conditions, changing state, persisting changes, logging, and returning results. Avoid both cramped code and unnecessary blank lines.
- Put each statement on its own line. Break long parameter lists, argument lists, conditions, and fluent chains across lines at logical boundaries; do not force short, readable expressions onto multiple lines.
- Prefer guard clauses and early returns over deeply nested branches. Match the existing convention for omitting braces around a single statement; use braces for multi-statement blocks or whenever omission would make the flow ambiguous.
- Keep methods focused and arrange operations in execution order. Use descriptive names for intermediate values when they clarify intent; do not compress distinct business steps into dense expressions.
- Use structured logging with named placeholders and relevant identifiers. Service methods that change entities should log at the beginning and after successful completion; read methods should have one caller log. Avoid redundant messages and never log OTPs, passwords, tokens, hashes, or other secrets.
- Preserve existing naming, indentation, line endings, and formatting conventions. Do not introduce unrelated formatting changes, and keep the repository rule against a trailing newline at the end of edited files.


## New Solution Structure

Create every new solution using this structure:

```text
FilePorter/
├── FilePorter.sln
├── Docs/SomeDocs.md
└── Src/
    ├── Program.cs
    ├── FilePorter.csproj
    ├── Domain/
    │   ├── Entities/         # BaseEntity, AggregateRoot, AdminUser
    │   ├── Enums/            # AdminRoles, OrderDirection, SmsServiceStatus
    │   └── Exceptions/       # BaseException + concrete exceptions
    ├── Application/
    │   ├── Contracts/        # Request/response DTOs
    │   ├── Interfaces/       # IRepository, IUnitOfWork, services abstractions
    │   ├── Services/         # Application services
    │   └── Validators/       # FluentValidation validators + filter
    ├── Framework/
    │   ├── Extensions/       # DependencyInjection, WebApplication, Queryable, DateTime …
    │   └── Utilities/        # Result, ErrorKeys, Pagination, helpers
    └── Infrastructure/
        ├── BackgroundServices/    # StartupHostedService (migrate + seed)
        ├── Data/                  # FilePorterDbContext, EntityConfigurations, interceptors
        ├── Migrations/            # EF FilePorter migrations
        ├── Repositories/          # Repository, UnitOfWork, concrete repositories
        ├── Seeders/               # FilePorterSeeder
        └── Services/              # JwtService, CacheService, CaptchaService, KavenegarService
```
- When an EF FilePorter schema migration requires transforming existing database data, put the SQL in a dedicated file under `Src/Infrastructure/ExplicitQueries/` and execute it from the migration. Ensure the SQL file is available when migrations run, preserve existing migration artifacts for supported upgrade paths, and verify the data transformation and upgrade sequence with representative data.

---

## Sample File Manager Implementations
- /Users/mehdi/Desktop/i4twins/projects/i4twins.repositories/Src/Application/Services/FileService.cs
- /Users/mehdi/Desktop/Developer/Farmoon/Src/Application/Services/FileService.cs
