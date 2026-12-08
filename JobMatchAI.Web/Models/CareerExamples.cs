using JobMatchAI.Domain;
using JobMatchAI.Domain.Enums;
namespace JobMatchAI.Web.Models;

// Educational catalog only: never enters the employer, application or verification database.
public sealed record CareerExample(string Program, string Title, EmploymentType Type, string Location, string[] Skills);
public static class CareerExamples
{
    private static readonly IReadOnlyList<CareerExample> Items = Build();
    private static IReadOnlyList<CareerExample> Build()
    {
        var result = new List<CareerExample>();
        void Add(string program, string[] titles, string[] skills, string[] extra, string[][]? roleSkills = null)
        {
            var types = new[] { EmploymentType.FullTime, EmploymentType.FullTime, EmploymentType.PartTime, EmploymentType.PartTime, EmploymentType.Internship, EmploymentType.Internship, EmploymentType.FullTime, EmploymentType.FullTime, EmploymentType.PartTime, EmploymentType.Internship };
            var all = titles.Concat(extra).ToArray();
            for (int i = 0; i < all.Length; i++)
                result.Add(new(program, all[i], types[i], i % 2 == 0 ? "Quezon City" : "Metro Manila", roleSkills is null ? skills : roleSkills[i]));
        }
        Add("BSIT", ["QA Analyst", "Systems Support Associate", "Website Content Assistant", "IT Helpdesk Assistant", "Software Testing Intern", "Network Operations Intern"], ["API Integration", "Software Testing", "IT Asset Management"], ["Junior Web Developer", "Data Support Associate", "Computer Lab Assistant", "IT Project Intern"],
            [
                ["Software Testing", "Test Case Design", "Bug Reporting"],
                ["Systems Administration", "Troubleshooting", "IT Asset Management"],
                ["Content Management", "HTML", "Digital Documentation"],
                ["IT Helpdesk", "Troubleshooting", "Customer Support"],
                ["Software Testing", "Test Case Design", "Bug Reporting"],
                ["Networking", "Network Monitoring", "TCP/IP"],
                ["HTML", "CSS", "JavaScript", "API Integration"],
                ["SQL", "Data Entry", "Data Validation"],
                ["Computer Maintenance", "IT Asset Management", "Technical Support"],
                ["Project Documentation", "Task Tracking", "Team Collaboration"]
            ]);
        Add("BSBA", ["Business Operations Associate", "Marketing Coordinator", "Sales Support Assistant", "Market Research Assistant", "Business Development Intern", "Operations Planning Intern"], ["Business Operations", "Market Research", "Sales Administration"], ["Customer Success Associate", "Purchasing Assistant", "Retail Support Assistant", "Finance Operations Intern"]);
        Add("BSHM", ["Guest Services Associate", "Banquet Operations Coordinator", "Cafe Service Assistant", "Events Support Assistant", "Hotel Operations Intern", "Catering Operations Intern"], ["Guest Relations", "Event Coordination", "Hospitality Operations"], ["Front Office Coordinator", "Food Service Supervisor Trainee", "Restaurant Service Assistant", "Housekeeping Operations Intern"]);
        Add("BSTM", ["Travel Operations Associate", "Tour Services Coordinator", "Booking Support Assistant", "Travel Content Assistant", "Tour Operations Intern", "Travel Documentation Intern"], ["Travel Documentation", "Itinerary Planning", "Tour Operations"], ["Reservations Associate", "Travel Service Coordinator", "Visitor Services Assistant", "Destination Marketing Intern"]);
        Add("BSN", ["Healthcare Records Associate", "Patient Services Coordinator", "Clinic Reception Assistant", "Health Records Assistant", "Hospital Administration Intern", "Supervised Nursing Education Practicum"], ["Health Records Management", "Medical Terminology", "Clinical Documentation"], ["Health Program Associate", "Medical Office Coordinator", "Clinic Records Clerk", "Community Health Education Intern"]);
        Add("BSPsych", ["People Operations Associate", "Research Project Coordinator", "Survey Data Assistant", "Recruitment Scheduling Assistant", "People Operations Intern", "Behavioral Research Intern"], ["Interview Scheduling", "Research Methods", "Employee Engagement"], ["HR Associate", "Research Support Associate", "Training Support Assistant", "Organizational Development Intern"]);
        Add("BSA", ["Accounts Payable Associate", "Payroll Associate", "Invoice Processing Assistant", "Accounting Records Assistant", "Audit Support Intern", "Finance Operations Intern"], ["Accounts Reconciliation", "Payroll Administration", "Invoice Processing"], ["Junior Bookkeeper", "Finance Records Associate", "Billing Assistant", "Tax Documentation Intern"]);
        Add("BSMT", ["Laboratory Records Associate", "Laboratory Supply Coordinator", "Lab Inventory Assistant", "Laboratory Data Assistant", "Laboratory Administration Intern", "Supervised Laboratory Quality Practicum"], ["Specimen Documentation", "Laboratory Inventory", "Quality Documentation"], ["Laboratory Quality Records Associate", "Health Data Coordinator", "Specimen Records Assistant", "Laboratory Safety Intern"]);
        Add("BSPHARM", ["Pharmacy Inventory Associate", "Pharmaceutical Supply Coordinator", "Pharmacy Stock Assistant", "Supply Records Assistant", "Pharmacy Administration Intern", "Supervised Pharmacy Inventory Practicum"], ["Pharmaceutical Inventory", "Stock Documentation", "Supply Chain Records"], ["Pharmacy Records Associate", "Inventory Control Coordinator", "Stock Records Clerk", "Pharmacy Logistics Intern"]);
        Add("BSPT", ["Rehabilitation Services Associate", "Therapy Operations Coordinator", "Therapy Reception Assistant", "Accessibility Program Assistant", "Rehabilitation Administration Intern", "Supervised Therapy Observation Practicum"], ["Rehabilitation Documentation", "Appointment Coordination", "Accessibility Support"], ["Rehabilitation Records Associate", "Patient Scheduling Coordinator", "Therapy Office Assistant", "Rehabilitation Services Intern"]);
        Add("BSRT", ["Imaging Records Associate", "Radiology Operations Coordinator", "Imaging Scheduling Assistant", "Imaging Inventory Assistant", "Radiology Administration Intern", "Supervised Imaging Observation Practicum"], ["Imaging Documentation", "Records Indexing", "Equipment Inventory"], ["Imaging Data Associate", "Diagnostic Office Coordinator", "Imaging Reception Assistant", "Radiology Records Intern"]);
        Add("BSND", ["Food Service Operations Associate", "Nutrition Program Coordinator", "Menu Records Assistant", "Food Inventory Assistant", "Food Service Administration Intern", "Supervised Nutrition Education Practicum"], ["Menu Documentation", "Food Inventory", "Food Safety Records"], ["Food Quality Records Associate", "Nutrition Services Coordinator", "Kitchen Records Assistant", "Community Nutrition Education Intern"]);
        Add("BPA", ["Program Administration Associate", "Community Program Coordinator", "Records Support Assistant", "Community Outreach Assistant", "Public Service Operations Intern", "Program Documentation Intern"], ["Records Administration", "Program Coordination", "Public Service Documentation"], ["Public Records Associate", "Community Services Coordinator", "Office Records Assistant", "Public Administration Intern"]);
        Add("BSBIO", ["Research Operations Associate", "Science Project Coordinator", "Field Data Assistant", "Literature Review Assistant", "Research Documentation Intern", "Supervised Biology Fieldwork Intern"], ["Research Documentation", "Field Data Collection", "Scientific Literature Review"], ["Science Records Associate", "Environmental Project Coordinator", "Research Records Assistant", "Science Outreach Intern"]);
        Add("OTHER", ["Office Operations Associate", "Service Operations Coordinator", "Document Processing Assistant", "Customer Operations Assistant", "Office Administration Intern", "Service Operations Intern"], ["Office Coordination", "Customer Operations", "Digital Documentation"], ["Administrative Associate", "Customer Service Associate", "Office Support Assistant", "General Operations Intern"]);
        return result.AsReadOnly();
    }
    public static IReadOnlyList<CareerExample> Search(string? program = null, string? type = null, string? query = null, string? where = null)
    {
        static bool Match(string value, string? term) => string.IsNullOrWhiteSpace(term) || value.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase);
        return Items.Where(x => (string.IsNullOrWhiteSpace(program) || AcademicPrograms.SameProgram(x.Program, program))
            && (string.IsNullOrWhiteSpace(type) || x.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase)) && Match(x.Location, where)
            && Match($"{x.Title} {AcademicPrograms.Label(x.Program)} {string.Join(" ", x.Skills)}", query)).ToList();
    }
}
