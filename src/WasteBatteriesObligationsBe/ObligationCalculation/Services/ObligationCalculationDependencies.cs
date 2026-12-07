using FluentValidation;
using Microsoft.Extensions.Options;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Mapping;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Repositories;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

// A grouping of the obligation calculation dependencies.
public sealed class ObligationCalculationDependencies(
    IObligationCalculationRepository repository,
    IUnitOfWork unitOfWork,
    IObligationCalculationMapper mapper,
    ObligationCalculationValidators validators,
    IOptions<ObligationCalculationConfig> config,
    IPomSubmissionClient submissions)
{
    public IObligationCalculationRepository Repository { get; } = repository;

    public IUnitOfWork UnitOfWork { get; } = unitOfWork;

    public IObligationCalculationMapper Mapper { get; } = mapper;

    public ObligationCalculationValidators Validators { get; } = validators;

    public IOptions<ObligationCalculationConfig> Config { get; } = config;

    public IPomSubmissionClient Submissions { get; } = submissions;
}

// The validators, grouped so the dependency constructor stays within its parameter limit.
public sealed class ObligationCalculationValidators(
    IValidator<ObligationCalculationBase> calculation,
    IValidator<CalculationData> calculationData,
    IValidator<SchemeSubmissionYear> schemeSubmissionYear,
    IValidator<ObligationCalculationFilterRequest> filter)
{
    public IValidator<ObligationCalculationBase> Calculation { get; } = calculation;

    public IValidator<CalculationData> CalculationData { get; } = calculationData;

    public IValidator<SchemeSubmissionYear> SchemeSubmissionYear { get; } = schemeSubmissionYear;

    public IValidator<ObligationCalculationFilterRequest> Filter { get; } = filter;
}
