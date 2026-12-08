using JobMatchAI.Domain.Enums;

namespace JobMatchAI.Web.Models;

/// <summary>
/// A starter skills catalog covering the WCC programs. Staff add it with one click and can then edit or remove
/// entries. Names are matched as whole words in resume text, so they use the wording resumes usually contain.
/// </summary>
public static class StarterSkills
{
    public static readonly IReadOnlyList<(string Name, Category Category, string Description)> All =
    [
        // Information technology
        ("Python", Category.Technical, "Programming language for scripting, data work and web back ends."),
        ("Java", Category.Technical, "Object-oriented programming language for applications and Android."),
        ("C#", Category.Technical, "Programming language for .NET applications."),
        ("JavaScript", Category.Technical, "Programming language for interactive web pages."),
        ("HTML", Category.Technical, "Markup language for web page structure."),
        ("CSS", Category.Technical, "Style sheet language for web page design."),
        ("PHP", Category.Technical, "Server-side scripting language for web applications."),
        ("SQL", Category.Technical, "Querying and managing relational databases."),
        ("ASP.NET", Category.Technical, "Microsoft framework for web applications and APIs."),
        ("Laravel", Category.Technical, "PHP framework for web applications."),
        ("React", Category.Technical, "JavaScript library for user interfaces."),
        ("Networking", Category.Technical, "Setting up and troubleshooting computer networks."),
        ("Cybersecurity", Category.Technical, "Protecting systems and data from security threats."),
        ("Technical Support", Category.Technical, "Helping users resolve hardware and software problems."),
        ("Data Analysis", Category.Technical, "Cleaning, analysing and presenting data to support decisions."),
        ("Git", Category.Tool, "Version control for source code."),
        ("Figma", Category.Tool, "Interface design and prototyping tool."),
        // Business and accountancy
        ("Accounting", Category.Technical, "Recording and reporting financial transactions."),
        ("Bookkeeping", Category.Technical, "Maintaining day-to-day financial records."),
        ("Auditing", Category.Technical, "Examining financial records for accuracy and compliance."),
        ("Taxation", Category.Technical, "Preparing and filing taxes under Philippine regulations."),
        ("Financial Analysis", Category.Technical, "Evaluating financial statements and performance."),
        ("Marketing", Category.Technical, "Planning and promoting products and services."),
        ("Digital Marketing", Category.Technical, "Promoting products through social media, search and email."),
        ("Sales", Category.Technical, "Identifying customers and closing sales."),
        ("Inventory Management", Category.Technical, "Tracking stock levels, orders and deliveries."),
        ("Microsoft Excel", Category.Tool, "Spreadsheets, formulas and data summaries."),
        ("Microsoft Word", Category.Tool, "Document preparation and formatting."),
        ("Microsoft PowerPoint", Category.Tool, "Presentation design and delivery."),
        ("QuickBooks", Category.Tool, "Accounting software for small businesses."),
        ("Canva", Category.Tool, "Graphic design tool for social media and print."),
        // Hospitality and tourism
        ("Front Office Operations", Category.Technical, "Guest check-in, reservations and front desk service."),
        ("Housekeeping", Category.Technical, "Room and facility cleaning standards in hotels."),
        ("Food and Beverage Service", Category.Technical, "Restaurant and banquet service."),
        ("Food Safety", Category.Technical, "Safe food handling and sanitation practices."),
        ("Event Management", Category.Technical, "Planning and running events and functions."),
        ("Tour Guiding", Category.Technical, "Leading tours and presenting destinations."),
        ("Travel Operations", Category.Technical, "Ticketing, itineraries and travel arrangements."),
        // Health and psychology
        ("Patient Care", Category.Technical, "Assessing and caring for patients' daily needs."),
        ("Basic Life Support", Category.Technical, "CPR and emergency response for cardiac arrest."),
        ("Counseling", Category.Technical, "Guiding clients through personal and career concerns."),
        ("Psychological Assessment", Category.Technical, "Administering and interpreting psychological tests."),
        // Additional WCC undergraduate program skills (self-reported, not licenses)
        ("Clinical Documentation", Category.Technical, "Recording clinical observations and care accurately."),
        ("Infection Prevention", Category.Technical, "Applying infection prevention and control procedures."),
        ("Specimen Handling", Category.Technical, "Handling and labeling laboratory specimens."),
        ("Laboratory Safety", Category.Technical, "Applying laboratory safety procedures."),
        ("Clinical Chemistry", Category.Technical, "Laboratory analysis of biochemical specimens."),
        ("Hematology", Category.Technical, "Knowledge of blood cell analysis and related laboratory procedures."),
        ("Microscopy", Category.Technical, "Using microscopes to examine specimens."),
        ("Quality Control", Category.Technical, "Monitoring procedural quality and accuracy."),
        ("Medication Safety", Category.Technical, "Knowledge of safe medication handling procedures."),
        ("Pharmacology", Category.Technical, "Knowledge of medication actions and uses."),
        ("Pharmacy Operations", Category.Technical, "Supporting pharmacy workflows and inventory."),
        ("Anatomy", Category.Technical, "Knowledge of human body structures."),
        ("Rehabilitation", Category.Technical, "Knowledge of rehabilitation practices."),
        ("Patient Assessment", Category.Technical, "Knowledge of patient assessment procedures."),
        ("Medical Imaging", Category.Technical, "Knowledge of diagnostic imaging workflows."),
        ("Radiation Safety", Category.Technical, "Knowledge of radiation protection principles."),
        ("Nutrition Assessment", Category.Technical, "Knowledge of nutritional assessment methods."),
        ("Meal Planning", Category.Technical, "Planning balanced meals and menus."),
        ("Food Service Management", Category.Technical, "Coordinating food service operations."),
        ("Scientific Research", Category.Technical, "Planning and conducting scientific investigations."),
        ("Environmental Monitoring", Category.Technical, "Collecting environmental observations and data."),
        ("Research Methods", Category.Technical, "Designing and evaluating research studies."),
        ("Human Resources", Category.Technical, "Supporting recruitment and personnel processes."),
        ("Public Administration", Category.Technical, "Knowledge of public sector administration."),
        ("Policy Analysis", Category.Technical, "Evaluating policy proposals and outcomes."),
        ("Report Writing", Category.Technical, "Preparing clear professional reports."),
        ("Project Coordination", Category.Technical, "Organizing project tasks and resources."),
        ("Reservations Management", Category.Technical, "Handling travel and hospitality reservations."),
        ("Guest Relations", Category.Technical, "Supporting guest satisfaction and service recovery."),
        // Soft skills
        ("Communication", Category.Soft, "Expressing ideas clearly in speech and writing."),
        ("Customer Service", Category.Soft, "Helping customers courteously and resolving concerns."),
        ("Teamwork", Category.Soft, "Working well with others toward shared goals."),
        ("Leadership", Category.Soft, "Guiding and motivating a team."),
        ("Problem Solving", Category.Soft, "Finding practical solutions to problems."),
        ("Critical Thinking", Category.Soft, "Analysing information to make sound judgments."),
        ("Time Management", Category.Soft, "Prioritising work and meeting deadlines."),
        ("Adaptability", Category.Soft, "Adjusting to new tasks, tools and situations."),
        // Languages
        ("English", Category.Language, "Professional spoken and written English."),
        ("Filipino", Category.Language, "Professional spoken and written Filipino."),
        ("Japanese", Category.Language, "Spoken and written Japanese."),
        ("Korean", Category.Language, "Spoken and written Korean."),
        ("Mandarin", Category.Language, "Spoken and written Mandarin Chinese.")
    ];
}
