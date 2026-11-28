# Learning Resources: Where to Learn What This Course Doesn't Teach

Good day, developer! This course teaches you to build one product, step by step, and it explains each new idea the moment you need it. It does not teach you the C# language from the first line, and it does not try to replace the documentation of the tools we use. Other people already do that well, and some of it is free. This page is a short list of where to go, so you can learn a thing properly and come back.

A word on how to use it. You don't need any of this before lesson 01. If a lesson uses a word or a piece of C# you can't follow, look in the [glossary](GLOSSARY.md) first, then come here. Every link answered on the day this page was written, which says the page exists, not that it is the best one for you. Sites move, so if one has gone, search for its title.

## If you are new to C#

The course assumes you can read simple C#: a class, a method, an `if`, a loop, a list. If that is new to you, spend a week or two on one of these first. All of them are free.

| What | Why start here |
|---|---|
| [C# documentation](https://learn.microsoft.com/en-us/dotnet/csharp/) | Microsoft's own reference and guides. The home for every question about the language |
| [A tour of C#](https://learn.microsoft.com/en-us/dotnet/csharp/tour-of-csharp/) | The whole language in an hour, with examples you can run |
| [C# for Beginners (video series)](https://learn.microsoft.com/en-us/shows/csharp-for-beginners/) | Short videos by the .NET team, for someone who has never written C# |
| [Get started with C# (Microsoft Learn path)](https://learn.microsoft.com/en-us/training/paths/get-started-c-sharp-part-1/) | Hands-on exercises in the browser, with nothing to install |
| [Write your first C# code (Microsoft Learn path)](https://learn.microsoft.com/en-us/training/paths/csharp-first-steps/) | A second, shorter path with the same style |
| [Exercism: C# track](https://exercism.org/tracks/csharp) | Small exercises you solve on your own machine, with feedback from volunteer mentors |
| [.NET learning hub](https://dotnet.microsoft.com/en-us/learn) | Everything above and more, gathered in one place |
| [W3Schools: C#](https://www.w3schools.com/cs/) | Quick, small examples, good for looking up one thing |

If you come from another language (Java, JavaScript, Python, Visual Basic), the tour of C# is enough to start.

## The tools in the course

These are the official documents for what we use. They are the place to go when a lesson shows you one option and you want the rest.

| Tool | Where to learn it | Cost |
|---|---|---|
| ASP.NET Core (the web host, minimal APIs) | [ASP.NET Core documentation](https://learn.microsoft.com/en-us/aspnet/core/) | Free |
| Blazor (the screens) | [Blazor documentation](https://learn.microsoft.com/en-us/aspnet/core/blazor/) | Free |
| Entity Framework Core (writes and migrations) | [EF Core documentation](https://learn.microsoft.com/en-us/ef/core/) | Free |
| PostgreSQL, and its full-text search | [The PostgreSQL tutorial](https://www.postgresql.org/docs/current/tutorial.html) and [Full text search](https://www.postgresql.org/docs/current/textsearch.html) | Free |
| SQL, by practice | [SQLBolt](https://sqlbolt.com/) for the basics, then [PostgreSQL Exercises](https://pgexercises.com/) | Free |
| Git | [Pro Git, the book](https://git-scm.com/book) | Free |
| Podman | [Podman documentation](https://podman.io/docs) | Free |
| xUnit (the tests) | [xUnit v3: getting started](https://xunit.net/docs/getting-started/v3/getting-started) | Free |
| Playwright (the browser tests) | [Playwright for .NET](https://playwright.dev/dotnet/docs/intro) | Free |

## The ideas behind the architecture

The course teaches each idea in a few paragraphs, as it is needed. These go much deeper.

**Free**

- [Architecting Modern Web Applications with ASP.NET Core and Azure](https://dotnet.microsoft.com/en-us/learn/aspnet/architecture), Microsoft's free e-book on layers, testing and deployment.
- [Modular Monolith with DDD](https://github.com/kgrzybek/modular-monolith-with-ddd), a large, well-documented example project, with its reasoning written down.
- [Domain-Driven Design, in Martin Fowler's words](https://martinfowler.com/bliki/DomainDrivenDesign.html), a short, clear introduction to the idea behind our aggregates.
- [The transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html), the pattern behind lesson 13, in one page.
- [The DDD Community](https://www.dddcommunity.org/), talks and articles from people who practice it.

**Paid**

- [Unit Testing: Principles, Practices, and Patterns](https://www.manning.com/books/unit-testing) (Vladimir Khorikov), on what makes a test worth having. It sits behind the way this course chooses its tests.
- [Dependency Injection: Principles, Practices, and Patterns](https://www.manning.com/books/dependency-injection-principles-practices-patterns) (Steven van Deursen and Mark Seemann), for the idea behind every `AddScoped` in the course.
- *Domain-Driven Design* (Eric Evans) and *Learning Domain-Driven Design* (Vlad Khononov): the first is the original and dense, the second is gentler and more recent. Both are on the shelves of the usual book sellers; search the title.

## Courses and video, free and paid

Prices and plans change, so look at each site before you decide.

| What | Cost | What it is |
|---|---|---|
| [Pluralsight: C#](https://www.pluralsight.com/paths/csharp) | Paid (subscription) | Structured video paths. Check the site for a trial |
| [Dometrain](https://dometrain.com/) | Paid | Courses on .NET topics. Check the site for the current list and any free ones |
| [learncs.org](https://www.learncs.org/) | Free | Beginner C# lessons in the browser |
| [Microsoft Learn](https://learn.microsoft.com/en-us/training/) | Free | The paths above, and many more on ASP.NET Core, EF Core and Azure |

## A suggested order

1. **Never wrote C#?** The tour of C#, then one Microsoft Learn path, then start the course. Look things up as you go.
2. **Never used SQL?** SQLBolt before lesson 05.
3. **Never used Git?** The first chapters of Pro Git before lesson 01, or learn it as lesson 01 uses it.
4. **Finished the course and want depth?** Pick the book that matches the part that interested you most: tests, dependency injection, or domain modeling.

Good luck, developer!

---

← [Start here](00-START-HERE.md)
