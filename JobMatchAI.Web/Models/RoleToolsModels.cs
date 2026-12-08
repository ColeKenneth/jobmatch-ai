using System.ComponentModel.DataAnnotations;
using JobMatchAI.Application.DTOs;
namespace JobMatchAI.Web.Models;

public class AccountDetailsForm
{
    [Required, StringLength(100)] public string FirstName { get; set; } = "";
    [StringLength(100)]
    public string? MiddleName
    {
        get; set;
    }
    [Required, StringLength(100)] public string LastName { get; set; } = "";
    public string? Email
    {
        get; set;
    }
}
public class EmploymentPageModel
{
    public EmploymentHistoryDto Form { get; set; } = new();
    public List<EmploymentHistoryDto> Records { get; set; } = [];
}
