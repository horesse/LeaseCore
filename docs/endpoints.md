# HTTP-эндпоинты

Все маршруты API это эндпоинты Wolverine.HTTP. Minimal API (`MapGet`, `MapGroup`) в модулях, `LeaseCore.Infrastructure` и хосте больше не используется. Остались только служебные маршруты чужих библиотек: `/health` и `/alive` из ServiceDefaults, OpenAPI и Scalar.

## Как выглядит эндпоинт

Эндпоинт это публичный статический метод публичного класса `*Endpoints` в папке `Endpoints` модуля:

```csharp
[Tags("Rate indexes")]
public static class RateIndexEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/rate-indexes/{code}/values")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<RateIndexValueDto>> Values(string code, ReferenceDbContext db, CancellationToken ct)
    {
        ...
    }

    [WolverinePut("/api/rate-indexes/{code}/values")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<(RateIndexValueDto, RateIndexValueSet)> SetValue(
        string code, SetRateIndexValueRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        ... // меняет db, SaveChanges не обязателен
        return (new RateIndexValueDto(row.Date, row.Value), new RateIndexValueSet(index.Code, row.Date, row.Value));
    }
}
```

- **Маршрут** пишется целиком в атрибуте `[WolverineGet]`, `[WolverinePost]`, `[WolverinePut]`, `[WolverineDelete]`. Ограничения вида `{id:long}` работают как раньше.
- **Политика** задаётся атрибутом `[Authorize(Policy = Policies.X)]`, без неё эндпоинт не пройдёт `EndpointPolicyTests`.
- **Тег OpenAPI** ставится атрибутом `[Tags]` на класс или на метод, если в классе несколько тегов. `OperationId` задаётся в атрибуте маршрута.
- **Параметры** Wolverine разбирает так. Параметр с именем из маршрута берётся из маршрута. Простой тип (число, строка, дата, enum, массив) берётся из query string. Сервис, `HttpContext`, `HttpRequest`, `ClaimsPrincipal` и `CancellationToken` подставляются. Первый сложный тип, которого нет в контейнере, становится телом запроса (JSON).
- **Ответ**: объект уходит как JSON 200, `IResult` и `Results<...>` исполняются как есть, файл отдаётся через `TypedResults.File` или `TypedResults.Stream`. Если обычный объект равен `null`, Wolverine отвечает 404.
- **Загрузка файла** читает `HttpRequest` через `FileUpload.ReadAsync`, как и раньше. Antiforgery Wolverine по умолчанию не проверяет, а `UseAntiforgery` в конвейере нет, поэтому `.DisableAntiforgery()` больше не нужен.

## Чем отличается от Minimal API

| Что | Как теперь |
|-----|-----------|
| Валидация тела | Валидатор FluentValidation для типа тела запускается сам (`UseFluentValidationProblemDetailMiddleware`), ответ 400 с `ValidationProblemDetails` по полям. Фильтр `.Validate<T>()` удалён |
| Необязательное тело | Wolverine не связывает `T? request` как необязательное тело: пустой запрос получил бы 415. Такой эндпоинт берёт `HttpRequest`, читает тело через `OptionalBody.ReadAsync<T>` (пустое тело даёт `null`) и помечается `[OptionalBody<T>]`, чтобы тело попало в OpenAPI-документ |
| `[AsParameters]` | Каждому члену нужен явный источник, например `[FromQuery]` (см. `PartyFilter`). Без атрибута Wolverine молча его пропускает |
| Сервисы | Берутся из scope запроса (`ServiceProviderSource.FromHttpContextRequestServices`), где уже отработали аутентификация и `UseCallerAccess`. `UnitScope`, DbContext, сервисы из фабрик (типизированные `HttpClient`, клиенты Aspire) и внутренние реализации публичных интерфейсов генерированный код берёт из контейнера, остальное создаёт сам |
| Неразбираемый query | `?page=abc` для числового параметра даёт 400 с ProblemDetails, как в Minimal API (`RejectUnparseableQueryValues`), а не запрос с `page = 0` |
| Компиляция | Код всех эндпоинтов генерируется и компилируется при старте (`RouteWarmup.Eager`). Ошибка генерации роняет старт, а не первый запрос |
| Транзакции | Запись идёт в транзакции Wolverine (`AutoApplyTransactions`, EF в режиме Eager): транзакция открывается до первого запроса, в конце middleware вызывает `SaveChangesAsync` и фиксирует данные вместе с исходящими сообщениями. Промежуточный `SaveChangesAsync` (нужен id новой строки) идёт в той же транзакции. Свою транзакцию эндпоинт не открывает. Чтение помечено `[NonTransactional]` на методе |
| Запросы между модулями | Обработчик запроса (`InvokeAsync<T>`, параметр сообщения называется `query`) только читает и помечен `[NonTransactional]` на классе. Иначе `AutoApplyTransactions` открыл бы ему транзакцию и фиксировал её с токеном вызывающего: когда браузер обрывает запрос (TanStack Query отменяет ненужную проверку), commit падает и EF пишет в лог «An error occurred using a transaction» |
| Сообщения | Эндпоинт возвращает их каскадом: вторым элементом кортежа (`(IResult, ContractChanged)`) или `OutgoingMessages`, если их несколько или они условны. Сервис, который пишет за эндпоинт (`PaymentIntake`), собирает сообщения у себя, эндпоинт их возвращает. `IDbContextOutbox` и `bus.PublishAsync` из эндпоинта не используются |

## Что проверяют тесты

- `EndpointConventionTests` (архтест): метод с атрибутом маршрута публичный и лежит в публичном классе `*Endpoints`, у каждого публичного метода такого класса есть маршрут, чтение помечено `[NonTransactional]` или читает через `IQuerySession`, запись идёт в транзакции Wolverine (`[NonTransactional]` на классе запрещён, на записи разрешён только по списку `OwnTheirTransaction` с причиной: приём и правка сотрудника удаляют созданную учётную запись Keycloak, если сохранение не прошло), сообщения не публикуются через `IDbContextOutbox`, и никто не вызывает `MapGet`, `MapGroup` и другие методы Minimal API. Wolverine молча пропускает непубличный класс или метод, поэтому без этого теста эндпоинт просто исчез бы.
- `HandlerConventionTests` (архтест): обработчик с параметром `query` помечен `[NonTransactional]`, а обработчик, который отвечает значением, не обрабатываемым дальше, называет параметр `query`.
- `EndpointPolicyTests` (интеграционный): у каждого маршрута есть именованная политика, анонимны только `/health`, `/alive` и `/api/tenant` (компания адреса для экранов до входа, `docs/multitenancy.md`). Эндпоинт платной функции помечен `[RequiresFeature]` на методе или классе (`TenancyRuleTests`).

## Новый эндпоинт

1. Добавьте метод в класс `*Endpoints` своего модуля, или создайте новый `public static class XEndpoints` с `[Tags]`.
2. Поставьте атрибут маршрута и `[Authorize(Policy = Policies.X)]`. На чтение добавьте `[NonTransactional]`, запись оставьте транзакционной и верните её события каскадом.
3. Если у тела запроса есть правила, опишите `AbstractValidator<TRequest>`. Модуль регистрирует валидаторы своей сборки в `AddXModule`, Wolverine подключит его сам.
4. Запустите API или любой интеграционный тест: если сгенерированный код не компилируется, старт упадёт с исключением, в котором есть этот код.
5. Прогоните `OpenApiDocumentTests`: он запишет изменившийся OpenAPI-документ в `src/clients/web/openapi.json`, из которого фронт генерирует клиент (`docs/web-api-client.md`). Закоммитьте файл вместе с эндпоинтом.
