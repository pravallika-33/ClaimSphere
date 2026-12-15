using ClaimSphere.Api.Models;

namespace ClaimSphere.DataGen;

// Names, places, businesses and cars the generator draws from. Made up; any likeness to real people is chance.
public static class Places
{
    public static readonly string[] FirstNames =
    {
        "Maria", "James", "Priya", "Daniel", "Aisha", "Kevin", "Sofia", "Ethan", "Grace", "Luis", "Hannah", "Omar", "Chloe", "Ryan", "Mei",
        "Victor", "Nora", "Samuel", "Elena", "Marcus", "Fatima", "Noah", "Olivia", "Diego", "Amara", "Liam", "Yuki", "Isabel", "Arjun",
        "Zoe", "Mateo", "Leah", "Andre", "Rachel", "Tomas", "Nadia", "Caleb", "Ivy", "Rafael", "Sara", "Jamal", "Emily", "Hector", "Ava",
        "Dmitri", "Lucy", "Kwame", "Claire", "Ravi", "Megan",
    };

    public static readonly string[] LastNames =
    {
        "Lopez", "Chen", "Patel", "Kim", "Rossi", "Nguyen", "Murphy", "Okafor", "Silva", "Brooks", "Cohen", "Ali", "Walsh", "Garcia", "Novak",
        "Reyes", "Johnson", "Shah", "Romano", "Kowalski", "Ibrahim", "Sullivan", "Tanaka", "Moreno", "Fischer", "Adeyemi", "Russo", "Hughes",
        "Morales", "Bianchi", "Park", "O'Brien", "Mehta", "Castillo", "Weber", "Mensah", "Doyle", "Ortiz", "Yamada", "Fernandes",
    };

    // State → its share of customers, and some towns with their ZIP codes.
    public static readonly (string State, double Share, (string City, string Zip)[] Towns)[] States =
    {
        ("NJ", 50, new[] { ("Hoboken", "07030"), ("Montclair", "07042"), ("Princeton", "08540"), ("Jersey City", "07302"), ("Morristown", "07960"),
            ("Edison", "08817"), ("Toms River", "08753"), ("Cherry Hill", "08002"), ("Red Bank", "07701"), ("Paramus", "07652") }),
        ("NY", 25, new[] { ("Yonkers", "10701"), ("White Plains", "10601"), ("Brooklyn", "11215"), ("Queens", "11375"), ("Staten Island", "10314"),
            ("New Rochelle", "10801") }),
        ("PA", 16, new[] { ("Allentown", "18101"), ("Bethlehem", "18018"), ("Philadelphia", "19103"), ("Doylestown", "18901"), ("Easton", "18042") }),
        ("CT", 9, new[] { ("Stamford", "06901"), ("Greenwich", "06830"), ("Norwalk", "06851"), ("New Haven", "06511") }),
    };

    public static readonly string[] Streets =
    {
        "Oak", "Maple", "Park", "Elm", "Pine", "Cedar", "Washington", "Lake", "Hill", "Main", "Church", "River", "Spring", "Highland", "Forest",
        "Walnut", "Chestnut", "Willow", "Sunset", "Orchard", "Prospect", "Grove", "Valley", "Ridge", "Meadow", "Broad", "Center", "Garden",
    };

    public static readonly string[] StreetKinds = { "St", "Ave", "Rd", "Ln", "Dr", "Ct", "Pl", "Way" };

    // Kinds of business: industry, the products it tends to buy beyond General Liability, and its size.
    public sealed record Industry(string Name, string[] NameWords, ProductLine[] Extras, int MinStaff, int MaxStaff, decimal RevenuePerStaff);

    public static readonly Industry[] Industries =
    {
        new("Restaurant", new[] { "Bistro", "Grill", "Kitchen", "Trattoria", "Diner" }, new[] { ProductLine.WorkersComp, ProductLine.Cyber }, 8, 40, 75000m),
        new("Retail store", new[] { "Outfitters", "Goods", "Market", "Boutique" }, new[] { ProductLine.WorkersComp, ProductLine.Cyber }, 3, 25, 120000m),
        new("Landscaping", new[] { "Landscaping", "Lawn & Garden", "Grounds" }, new[] { ProductLine.WorkersComp, ProductLine.CommercialAuto }, 5, 30, 80000m),
        new("Construction", new[] { "Builders", "Construction", "Contracting" }, new[] { ProductLine.WorkersComp, ProductLine.CommercialAuto }, 6, 60, 150000m),
        new("Dental practice", new[] { "Dental", "Smiles", "Family Dentistry" }, new[] { ProductLine.MedicalMalpractice, ProductLine.WorkersComp, ProductLine.Cyber }, 4, 20, 140000m),
        new("Medical clinic", new[] { "Medical Group", "Family Health", "Clinic" }, new[] { ProductLine.MedicalMalpractice, ProductLine.WorkersComp, ProductLine.Cyber, ProductLine.EmploymentPractices }, 6, 45, 160000m),
        new("IT consulting", new[] { "Tech Partners", "Systems", "Digital" }, new[] { ProductLine.ProfessionalLiability, ProductLine.Cyber, ProductLine.EmploymentPractices }, 3, 35, 180000m),
        new("Accounting firm", new[] { "Accounting", "CPAs", "Tax & Advisory" }, new[] { ProductLine.ProfessionalLiability, ProductLine.Cyber }, 3, 25, 150000m),
        new("Real estate agency", new[] { "Realty", "Properties", "Homes" }, new[] { ProductLine.ProfessionalLiability, ProductLine.EmploymentPractices }, 4, 30, 130000m),
        new("Architecture firm", new[] { "Architects", "Design Studio" }, new[] { ProductLine.ProfessionalLiability, ProductLine.Cyber }, 3, 20, 140000m),
        new("Auto repair", new[] { "Auto Care", "Garage", "Motors" }, new[] { ProductLine.WorkersComp, ProductLine.CommercialAuto }, 4, 18, 110000m),
        new("Cleaning services", new[] { "Cleaning Co.", "Janitorial", "Maids" }, new[] { ProductLine.WorkersComp, ProductLine.CommercialAuto }, 5, 50, 45000m),
        new("Fitness studio", new[] { "Fitness", "Yoga", "Athletic Club" }, new[] { ProductLine.WorkersComp, ProductLine.EmploymentPractices }, 4, 25, 60000m),
        new("Nonprofit", new[] { "Foundation", "Community Center", "Association" }, new[] { ProductLine.DirectorsAndOfficers, ProductLine.EmploymentPractices }, 3, 30, 70000m),
        new("Software company", new[] { "Labs", "Software", "Cloud" }, new[] { ProductLine.DirectorsAndOfficers, ProductLine.Cyber, ProductLine.ProfessionalLiability, ProductLine.EmploymentPractices }, 8, 60, 220000m),
    };

    public static readonly string[] BusinessNamePrefixes =
    {
        "Harbor Point", "Summit", "Bluebird", "Northside", "Atlas", "Maple Street", "Riverside", "Keystone", "Garden State", "Liberty",
        "Evergreen", "Silver Lake", "Pioneer", "Beacon", "Crescent", "Union", "Highpoint", "Brookside", "Ironbound", "Seaside",
    };

    // Cars: make, model, how ClaimSphere classes it, its value new, and the first three VIN characters.
    public static readonly (string Make, string Model, VehicleClass Class, decimal Value, string Wmi)[] Cars =
    {
        ("Toyota", "Camry", VehicleClass.Standard, 28000m, "4T1"), ("Toyota", "RAV4", VehicleClass.Standard, 31000m, "2T3"),
        ("Honda", "Civic", VehicleClass.Standard, 25000m, "2HG"), ("Honda", "CR-V", VehicleClass.Standard, 32000m, "5J6"),
        ("Ford", "F-150", VehicleClass.Standard, 45000m, "1FT"), ("Ford", "Escape", VehicleClass.Standard, 29000m, "1FM"),
        ("Chevrolet", "Equinox", VehicleClass.Standard, 28000m, "2GN"), ("Hyundai", "Tucson", VehicleClass.Standard, 29000m, "5NM"),
        ("Subaru", "Outback", VehicleClass.Standard, 31000m, "4S4"), ("Nissan", "Rogue", VehicleClass.Standard, 29000m, "JN8"),
        ("Jeep", "Grand Cherokee", VehicleClass.Standard, 42000m, "1C4"), ("Kia", "Telluride", VehicleClass.Standard, 38000m, "5XY"),
        ("BMW", "X5", VehicleClass.Luxury, 65000m, "5UX"), ("Mercedes-Benz", "C-Class", VehicleClass.Luxury, 48000m, "W1K"),
        ("Audi", "Q5", VehicleClass.Luxury, 47000m, "WA1"), ("Lexus", "RX", VehicleClass.Luxury, 52000m, "2T2"),
        ("Tesla", "Model 3", VehicleClass.EV, 42000m, "5YJ"), ("Tesla", "Model Y", VehicleClass.EV, 47000m, "7SA"),
        ("Ford", "Mustang Mach-E", VehicleClass.EV, 45000m, "3FM"), ("Hyundai", "Ioniq 5", VehicleClass.EV, 44000m, "KM8"),
    };

    // Work vans and trucks for Commercial Auto.
    public static readonly (string Make, string Model, VehicleClass Class, decimal Value, string Wmi)[] WorkVehicles =
    {
        ("Ford", "Transit", VehicleClass.Standard, 48000m, "1FT"), ("Ram", "ProMaster", VehicleClass.Standard, 46000m, "3C6"),
        ("Chevrolet", "Silverado 2500", VehicleClass.Standard, 52000m, "1GC"), ("Mercedes-Benz", "Sprinter", VehicleClass.Standard, 58000m, "W1Y"),
        ("Ford", "F-250", VehicleClass.Standard, 50000m, "1FT"), ("Nissan", "NV200", VehicleClass.Standard, 32000m, "3N6"),
    };
}
