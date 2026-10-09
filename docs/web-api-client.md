# API-клиент фронтенда

Типы, Zod-схемы, функции запросов и хуки TanStack Query для `src/clients/web` генерирует [orval](https://orval.dev) из OpenAPI-документа API, для админки платформы `src/clients/platform` так же из документа платформы (`src/clients/platform/openapi.json`). Руками типы ответов и запросов не пишем: они расходились с бэкендом.

## Как это устроено

```
эндпоинты Wolverine.HTTP ──► OpenAPI-документ API ──► src/clients/web/openapi.json (в git)
                                                              │
                                              pnpm api (orval.config.ts)
                                                              ▼
                                   src/clients/web/src/api/generated (не в git)
                                     model/*.zod.ts     Zod-схема и тип на каждую схему документа
                                     <tag>/<tag>.ts     функция запроса и хук на каждую операцию
```

- **Документ** строит сам API (`AddOpenApi` в `ApiReference.cs`) при любом `OpenApi:Enabled`; флаг включает только маршруты `/openapi/v1.json` и `/scalar`. Копия документа лежит в `src/clients/web/openapi.json`. Платформа строит свой документ с теми же правилами (`UseLeaseCoreContract` из `LeaseCore.Infrastructure/Web/OpenApiContract.cs`), его копия в `src/clients/platform/openapi.json`.
- **Синхронность** проверяет интеграционный тест `OpenApiDocumentTests`: он сравнивает документы работающих API и платформы с копиями. Если они разошлись, тест записывает новый документ в `openapi.json` и падает. Локально достаточно прогнать тест и закоммитить файл, в CI незакоммиченный документ роняет сборку. Тот же тест проверяет, что у каждой операции есть уникальный `operationId`.
- **Генерация** идёт в `pnpm dev` и `pnpm build` (их запускают AppHost и CI), отдельно её запускает `pnpm api`. Папка `src/api/generated` в `.gitignore`: правится только через API и `orval.config.ts`.

## Что подправляет документ

Генератор ASP.NET Core описывает API не совсем так, как оно отвечает. `OpenApiContract.cs` поправляет это при построении документа:

| Что | Как |
|-----|-----|
| Имя операции | `operationId` берётся из метода эндпоинта: `DealEndpoints.Board` → `dealBoard`, отсюда функция `dealBoard()` и хук `useDealBoard()`. Wolverine по умолчанию даёт `GET_api_deals` и пишет его же в summary и description, их убираем |
| Числа | `JsonSerializerDefaults.Web` читает числа и из строк, поэтому генератор пишет `["integer", "string"]` с шаблоном. API всегда отвечает числом, остаётся `integer` или `number` |
| Маскирование (ORG-9) | Поле с `[Sensitive]`, которое не строка, пишется своим конвертером, и генератор описывал его как что угодно (`{}`). Теперь enum получает свои значения, а само поле отдельную схему, где кроме значений есть маска `***` |
| Необязательное тело | Эндпоинт, который читает тело через `OptionalBody.ReadAsync<T>`, помечается `[OptionalBody<T>]`. В документе у него появляется необязательное JSON-тело `T` |
| Запросы | Параметры конструктора record генератор считает обязательными. Это верно для ответа, но не для запроса: пропущенное nullable-поле читается как `null`. В схемах, которые встречаются только в запросах, nullable-поля необязательны |

Новый эндпоинт ничего особого не требует: имя операции даст метод, типы дадут record'ы. Файлы (загрузка через `FileUpload.ReadAsync`, выгрузка через `TypedResults.File`) в документе без тела, их фронт отправляет и скачивает через `upload` и `download` из `src/api/client.ts`.

## Как писать фронт

**Типы** берутся из `@/api/generated/model`. Имя схемы совпадает с именем C#-типа: `DealCard`, `ContractDto`, `PartyListItem`. Тип это вход Zod-схемы (`z.input`), даты в нём строки `yyyy-MM-dd`, моменты строки ISO 8601. Если имя на экране удобнее, импортируйте с псевдонимом: `import type { DictionaryDto as Dictionary } from "@/api/generated/model"`.

**Чтение** идёт через сгенерированный хук:

```ts
import { useDealBoard } from "@/api/generated/deals/deals";

const board = useDealBoard({ q, productId, stalled }, { query: { placeholderData: keepPreviousData, refetchInterval: 60_000 } });
```

Хук с параметром пути сам ждёт, пока параметр появится (`enabled: !!id`). Своё условие передаётся в `query.enabled`. Параметр query string со значением `undefined` в адрес не попадает, `null` уходит строкой `"null"`, поэтому пустой фильтр передавайте как `undefined`.

**Запись** идёт через сгенерированный хук мутации. Переменные это параметры пути и `data` с телом:

```ts
const invalidate = useInvalidate();
const create = useDictionaryCreateEntry({ mutation: { onSuccess: () => invalidate("/api/dictionaries") } });
create.mutate({ code, data: { name, validFrom } });
```

**Ключи кэша** сгенерированные хуки строят по сегментам пути: `/api/dictionaries/{code}/entries?onDate=…` даёт `["api", "dictionaries", code, "entries", { onDate }]`. Поэтому префикс пути накрывает ресурс и всё, что под ним: `useInvalidate()("/api/dictionaries")` и `apiKey("/api/dictionaries")` из `@/api/query` обновляют все запросы справочников.

**Особые случаи** решаются сгенерированной функцией, без хука:

- поиск или предпросмотр методом POST читается через `useQuery({ queryKey, queryFn: ({ signal }) => searchSearchContracts(body, { signal }) })`;
- 404 как «ещё нет» оборачивается в `orNull(dealGet(id))` из `@/api/query`;
- одна кнопка на два эндпоинта (архив и возврат) это `useMutation` с двумя функциями.

В `features/<feature>/api.ts` остаются только такие обёртки, мутации с инвалидацией и то, что относится к интерфейсу: подписи статусов, форматирование, фильтры адресной строки.

## Проверка ответов

Каждый ответ сверяется со своей Zod-схемой в `apiFetch` (`src/api/client.ts`), через который идут все сгенерированные запросы. В режиме разработки и в сценариях Playwright (`Browser.SignInAsync` ставит `leaseCoreStrictAnswers`) несовпадение бросает ошибку с путём и списком расхождений, так что разошедшийся с документом ответ виден сразу и роняет e2e. В production несовпадение пишется в консоль, а экран получает ответ как есть.

## Когда что-то не сходится

| Симптом | Что делать |
|---------|-----------|
| `OpenApiDocumentTests` упал | Документ изменился и уже записан в `openapi.json`. Пересоберите фронт (`pnpm build` в `src/clients`), поправьте то, что перестало компилироваться, и закоммитьте файл |
| Тип на фронте не тот | Поправьте C#-тип или `OpenApiContract.cs`, а не сгенерированный код. Обходить тип через `as` нельзя |
| В консоли «the answer does not match openapi.json» | API отвечает не так, как описывает документ. Обычно это поле, которое пишется своим конвертером или маскируется. Опишите его в `LeaseCore.Infrastructure/Web/OpenApiContract.cs` |
